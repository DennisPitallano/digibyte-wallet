using System.Net;
using System.Text.Json;
using DigiByte.NodeApi.Console;

namespace DigiByte.NodeApi.Tests;

/// <summary>specs/038 T020: the API description the console is built from, served in Production with the console tags.</summary>
public class OpenApiConsoleExtensionsTests
{
    private static async Task<JsonElement> LoadAsync(NodeApiTestHost h)
    {
        var res = await h.Http.GetAsync("/openapi/v1.json");
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        return JsonDocument.Parse(await res.Content.ReadAsStringAsync()).RootElement;
    }

    private static JsonElement Operation(JsonElement doc, string path, string method) =>
        doc.GetProperty("paths").GetProperty(path).GetProperty(method.ToLowerInvariant());

    [Fact]
    public async Task EveryOperation_HasAccessEffectAndSummary()
    {
        await using var h = await NodeApiTestHost.StartAsync(digiDollar: true);
        var doc = await LoadAsync(h);

        var problems = new List<string>();
        foreach (var path in doc.GetProperty("paths").EnumerateObject())
        foreach (var op in path.Value.EnumerateObject())
        {
            if (op.Value.ValueKind != JsonValueKind.Object || !op.Value.TryGetProperty("responses", out _)) continue;
            var name = $"{op.Name.ToUpperInvariant()} {path.Name}";
            if (!op.Value.TryGetProperty(NodeApiOperationTransformer.AccessExtension, out _)) problems.Add($"{name}: no access");
            if (!op.Value.TryGetProperty(NodeApiOperationTransformer.EffectExtension, out _)) problems.Add($"{name}: no effect");
            if (!op.Value.TryGetProperty("summary", out var s) || string.IsNullOrWhiteSpace(s.GetString())) problems.Add($"{name}: no summary");
        }

        Assert.Empty(problems);
    }

    [Theory]
    [InlineData("/api/blockchain/info", "GET", "public", "read")]
    [InlineData("/api/status", "GET", "public", "read")]
    [InlineData("/api/wallet/newaddress", "GET", "operator", "change")]
    [InlineData("/api/network/peers", "GET", "operator", "read")]
    [InlineData("/api/util/stop", "POST", "operator", "change")]
    [InlineData("/api/digidollar/balance", "GET", "wallet-scoped", "read")]
    [InlineData("/api/digidollar/send", "POST", "wallet-scoped", "change")]
    [InlineData("/api/digidollar/oracle/price", "GET", "public", "read")]
    public async Task Operations_AreTaggedFromTheSameListsTheServerEnforces(string path, string method, string access, string effect)
    {
        await using var h = await NodeApiTestHost.StartAsync(digiDollar: true);
        var op = Operation(await LoadAsync(h), path, method);

        Assert.Equal(access, op.GetProperty(NodeApiOperationTransformer.AccessExtension).GetString());
        Assert.Equal(effect, op.GetProperty(NodeApiOperationTransformer.EffectExtension).GetString());
    }

    [Fact]
    public async Task PostReads_CarryAnExampleBody()
    {
        await using var h = await NodeApiTestHost.StartAsync();
        var op = Operation(await LoadAsync(h), "/api/tx/decode", "POST");

        Assert.Equal(JsonValueKind.Object, op.GetProperty(NodeApiOperationTransformer.ExampleExtension).ValueKind);
    }

    [Fact]
    public async Task Description_NamesNoSecrets()
    {
        await using var h = await NodeApiTestHost.StartAsync(digiDollar: true);
        var text = await h.Http.GetStringAsync("/openapi/v1.json");

        Assert.DoesNotContain(NodeApiTestHost.OperatorKey, text);
        Assert.DoesNotContain("dd-test-wallet-name", text);
        Assert.DoesNotContain("test-rpc-password", text);
    }
}
