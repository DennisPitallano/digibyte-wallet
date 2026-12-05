using System.Net;
using System.Text.RegularExpressions;
using DigiByte.NodeApi.Console;

namespace DigiByte.NodeApi.Tests;

/// <summary>
/// specs/038 T018, T031: the console rules (contracts/console-guard.md G1–G3), run through the real pipeline against a
/// stub node whose call counts prove a refused request never reached it.
/// </summary>
public class ConsoleGuardTests
{
    private const string Height = "/api/blockchain/height";

    // ---------- G1: 30 a minute per visitor ----------

    [Fact]
    public async Task ConsoleRequests_Over30AMinute_Get429_WithRetryAfter()
    {
        await using var h = await NodeApiTestHost.StartAsync();

        for (var i = 0; i < ConsoleGuard.RequestsPerMinute; i++)
            Assert.Equal(HttpStatusCode.OK, (await h.SendAsync(HttpMethod.Get, Height, console: true)).StatusCode);
        var refused = await h.SendAsync(HttpMethod.Get, Height, console: true);

        Assert.Equal(HttpStatusCode.TooManyRequests, refused.StatusCode);
        Assert.True(refused.Headers.RetryAfter?.Delta > TimeSpan.Zero);
        Assert.Contains("console rate limit", await refused.Content.ReadAsStringAsync());
        Assert.Equal(ConsoleGuard.RequestsPerMinute, h.Node.CallsTo("getblockcount"));
    }

    [Fact]
    public async Task RefusedConsoleRequests_CountTowardTheLimit()
    {
        await using var h = await NodeApiTestHost.StartAsync();

        for (var i = 0; i < ConsoleGuard.RequestsPerMinute; i++)
            await h.SendAsync(HttpMethod.Post, "/api/wallet/send", "{}", console: true);

        Assert.Equal(HttpStatusCode.TooManyRequests, (await h.SendAsync(HttpMethod.Get, Height, console: true)).StatusCode);
    }

    [Fact]
    public async Task EachVisitor_HasTheirOwnBudget()
    {
        await using var h = await NodeApiTestHost.StartAsync();

        for (var i = 0; i < ConsoleGuard.RequestsPerMinute; i++)
            await h.SendAsync(HttpMethod.Get, Height, console: true, visitorIp: "198.51.100.1");

        Assert.Equal(HttpStatusCode.TooManyRequests,
            (await h.SendAsync(HttpMethod.Get, Height, console: true, visitorIp: "198.51.100.1")).StatusCode);
        Assert.Equal(HttpStatusCode.OK,
            (await h.SendAsync(HttpMethod.Get, Height, console: true, visitorIp: "198.51.100.2")).StatusCode);
    }

    [Fact]
    public async Task VisitorHeader_FromAnUntrustedPeer_DoesNotBuyMoreRequests()
    {
        await using var h = await NodeApiTestHost.StartAsync();

        for (var i = 0; i < ConsoleGuard.RequestsPerMinute; i++)
            await h.SendAsync(HttpMethod.Get, Height, console: true, peer: "192.168.1.20", visitorIp: $"198.51.100.{i + 1}");

        Assert.Equal(HttpStatusCode.TooManyRequests,
            (await h.SendAsync(HttpMethod.Get, Height, console: true, peer: "192.168.1.20", visitorIp: "198.51.100.200")).StatusCode);
    }

    // ---------- G3: wallet and DigiPay traffic is untouched ----------

    [Fact]
    public async Task RequestsWithoutTheConsoleHeader_AreNotLimitedOrBlocked()
    {
        await using var h = await NodeApiTestHost.StartAsync();

        for (var i = 0; i < ConsoleGuard.RequestsPerMinute + 10; i++)
            Assert.Equal(HttpStatusCode.OK, (await h.Http.GetAsync(Height)).StatusCode);
    }

    // ---------- G2: read-only ----------

    [Theory]
    [InlineData("POST", "/api/wallet/send", "{\"address\":\"dgb1qtest\",\"amount\":1}", "sendtoaddress")]
    [InlineData("GET", "/api/wallet/newaddress", null, "getnewaddress")]
    [InlineData("POST", "/api/util/stop", null, "stop")]
    [InlineData("POST", "/api/keys/import/privkey", "{\"privateKey\":\"x\"}", "importprivkey")]
    [InlineData("POST", "/api/tx/broadcast", "{\"hex\":\"00\"}", "sendrawtransaction")]
    public async Task ChangeRoutes_AreRefusedFromTheConsole_EvenWithAValidKey(string method, string path, string? body, string rpc)
    {
        await using var h = await NodeApiTestHost.StartAsync();

        var res = await h.SendAsync(new HttpMethod(method), path, body, console: true, key: NodeApiTestHost.OperatorKey);

        Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);
        Assert.Contains("read-only console", await res.Content.ReadAsStringAsync());
        Assert.Equal(0, h.Node.CallsTo(rpc));
    }

    [Fact]
    public async Task DigiDollarMint_IsRefusedFromTheConsole_EvenWithAValidKey()
    {
        await using var h = await NodeApiTestHost.StartAsync(digiDollar: true);

        var res = await h.SendAsync(HttpMethod.Post, "/api/digidollar/mint", "{}", console: true, key: NodeApiTestHost.OperatorKey);

        Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);
        Assert.Equal(0, h.Node.CallsTo("mintdigidollar"));
    }

    [Fact]
    public async Task UnknownRoutes_AreRefusedFromTheConsole()
    {
        await using var h = await NodeApiTestHost.StartAsync();

        var res = await h.SendAsync(HttpMethod.Get, "/api/never/heard/of/it", console: true);

        Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);
    }

    [Fact]
    public async Task ChangeRoutes_WithoutTheConsoleHeader_BehaveAsBefore()
    {
        await using var h = await NodeApiTestHost.StartAsync();

        var res = await h.SendAsync(HttpMethod.Post, "/api/util/stop");

        Assert.Equal(HttpStatusCode.Unauthorized, res.StatusCode); // the operator gate, not the console guard
    }

    // ---------- SC-005: every gated read stays gated from the console ----------

    public static TheoryData<string, string> GatedReads()
    {
        var data = new TheoryData<string, string>();
        foreach (var r in ConsoleRouteCatalog.Routes.Where(r => r.Effect == RouteEffect.Read))
            if (NodeApiOperationTransformer.AccessOf(r.Template) != "public")
                data.Add(r.Method, r.Template);
        return data;
    }

    [Fact]
    public void ThereAreGatedReadsToCheck() => Assert.True(GatedReads().Count >= 10);

    [Theory]
    [MemberData(nameof(GatedReads))]
    public async Task GatedReads_FromTheConsole_NeedTheKey(string method, string template)
    {
        await using var h = await NodeApiTestHost.StartAsync(digiDollar: true);
        var path = FillPath(template);
        var body = ConsoleRouteCatalog.Find(method, template)?.ExampleBody ?? (method == "POST" ? "{}" : null);

        var none = await h.SendAsync(new HttpMethod(method), path, body, console: true, visitorIp: "198.51.100.10");
        var wrong = await h.SendAsync(new HttpMethod(method), path, body, console: true, key: "not-the-key-1234", visitorIp: "198.51.100.11");

        Assert.Equal(HttpStatusCode.Unauthorized, none.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, wrong.StatusCode);
        Assert.DoesNotContain("not-the-key-1234", await wrong.Content.ReadAsStringAsync());
    }

    // ---------- T031: the operator key works from the console for reads ----------

    [Fact]
    public async Task OperatorRead_WithTheKey_FromTheConsole_Answers()
    {
        await using var h = await NodeApiTestHost.StartAsync();

        var res = await h.SendAsync(HttpMethod.Get, "/api/network/peers", console: true, key: NodeApiTestHost.OperatorKey);

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Equal(1, h.Node.CallsTo("getpeerinfo"));
    }

    [Fact]
    public async Task OperatorRead_WithAWrongKey_FromTheConsole_IsRefused_AndNeverReachesTheNode()
    {
        await using var h = await NodeApiTestHost.StartAsync();

        var res = await h.SendAsync(HttpMethod.Get, "/api/network/peers", console: true, key: "wrong-key-5678");

        Assert.Equal(HttpStatusCode.Unauthorized, res.StatusCode);
        Assert.DoesNotContain("wrong-key-5678", await res.Content.ReadAsStringAsync());
        Assert.Equal(0, h.Node.CallsTo("getpeerinfo"));
    }

    private static string FillPath(string template) =>
        Regex.Replace(template, @"\{[^}]+\}", m => m.Value.Contains("height", StringComparison.OrdinalIgnoreCase) || m.Value.Contains("count", StringComparison.OrdinalIgnoreCase) ? "1" : "abc123");
}
