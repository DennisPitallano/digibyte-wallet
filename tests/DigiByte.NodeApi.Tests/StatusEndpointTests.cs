using System.Net;
using System.Text.Json;

namespace DigiByte.NodeApi.Tests;

/// <summary>specs/038 T009: <c>GET /api/status</c> (contracts/status-endpoint.md S1–S4).</summary>
public class StatusEndpointTests
{
    [Fact]
    public async Task Status_HealthyNode_Answers200_WithEveryFigure()
    {
        await using var h = await NodeApiTestHost.StartAsync();

        var res = await h.Http.GetAsync("/api/status");
        var json = JsonDocument.Parse(await res.Content.ReadAsStringAsync()).RootElement;

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Equal("ok", json.GetProperty("state").GetString());
        Assert.Equal("mainnet", json.GetProperty("network").GetString());
        Assert.Equal(100, json.GetProperty("blocks").GetInt32());
        Assert.Equal(8, json.GetProperty("peers").GetInt32());
        Assert.True(json.GetProperty("lastBlockAgeSeconds").GetProperty("available").GetBoolean());
        Assert.Equal(5, json.GetProperty("mempoolTxCount").GetProperty("value").GetInt32());
        Assert.False(json.GetProperty("digiDollar").GetProperty("enabled").GetBoolean());
        Assert.Equal(48_318_382_080L, json.GetProperty("sizeOnDiskBytes").GetProperty("value").GetInt64());
        Assert.False(json.GetProperty("pruned").GetBoolean());
        Assert.True(json.TryGetProperty("takenAt", out _));
    }

    [Fact]
    public async Task Health_KeepsItsShape_WithoutTheDiskSize()
    {
        await using var h = await NodeApiTestHost.StartAsync();

        var body = await h.Http.GetStringAsync("/api/health");

        Assert.DoesNotContain("sizeOnDisk", body);
        Assert.DoesNotContain("pruned", body);
    }

    [Fact]
    public async Task Status_IsNeverCached()
    {
        await using var h = await NodeApiTestHost.StartAsync();

        var res = await h.Http.GetAsync("/api/status");

        Assert.True(res.Headers.CacheControl?.NoStore);
    }

    [Fact]
    public async Task Status_NeedsNoKey_EvenFromTheConsole()
    {
        await using var h = await NodeApiTestHost.StartAsync();

        var res = await h.SendAsync(HttpMethod.Get, "/api/status", console: true);

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
    }

    [Fact]
    public async Task Status_UnreachableNode_Answers503_WithTheSameShape()
    {
        await using var h = await NodeApiTestHost.StartAsync();
        h.Node.Results["getblockchaininfo"] = new StubRpcError(-1, "connection refused");

        var res = await h.Http.GetAsync("/api/status");
        var json = JsonDocument.Parse(await res.Content.ReadAsStringAsync()).RootElement;

        Assert.Equal(HttpStatusCode.ServiceUnavailable, res.StatusCode);
        Assert.Equal("unreachable", json.GetProperty("state").GetString());
        Assert.False(json.GetProperty("mempoolTxCount").GetProperty("available").GetBoolean());
    }

    [Fact]
    public async Task Status_RevealsNoSecretsOrPeerAddresses()
    {
        await using var h = await NodeApiTestHost.StartAsync(digiDollar: true);

        var body = await h.Http.GetStringAsync("/api/status");

        Assert.DoesNotContain(NodeApiTestHost.OperatorKey, body);
        Assert.DoesNotContain("dd-test-wallet-name", body);
        Assert.DoesNotContain("test-rpc-password", body);
        Assert.DoesNotContain("test-rpc-user", body);
        Assert.DoesNotContain("203.0.113.50", body);
    }

    [Fact]
    public async Task Status_ManyCallersInOneWindow_AskTheNodeOnce()
    {
        await using var h = await NodeApiTestHost.StartAsync();

        await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => h.Http.GetAsync("/api/status")));

        Assert.Equal(1, h.Node.CallsTo("getmempoolinfo"));
    }
}
