using DigiByte.NodeApi.Console;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace DigiByte.NodeApi.Tests;

/// <summary>specs/038 T017: every mapped route is classified, and the classification is right where it matters.</summary>
public class ConsoleRouteCatalogTests
{
    [Fact]
    public async Task EveryMappedRoute_IsInTheCatalog()
    {
        await using var h = await NodeApiTestHost.StartAsync(digiDollar: true);
        var sources = h.App.Services.GetServices<EndpointDataSource>();

        var missing = new List<string>();
        var count = 0;
        foreach (var endpoint in sources.SelectMany(s => s.Endpoints).OfType<RouteEndpoint>())
        {
            var template = "/" + (endpoint.RoutePattern.RawText ?? "").TrimStart('/');
            if (template.StartsWith("/openapi", StringComparison.OrdinalIgnoreCase)) continue;
            var methods = endpoint.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods ?? ["GET"];
            foreach (var method in methods)
            {
                count++;
                if (ConsoleRouteCatalog.Find(method, template) is null) missing.Add($"{method} {template}");
            }
        }

        Assert.True(count > 90, $"only {count} routes found");
        Assert.Empty(missing);
    }

    [Fact]
    public void Catalog_HasNoDuplicates()
    {
        var dupes = ConsoleRouteCatalog.Routes.GroupBy(r => r.Key).Where(g => g.Count() > 1).Select(g => g.Key);
        Assert.Empty(dupes);
    }

    [Theory]
    [InlineData("GET", "/api/blockchain/info", RouteEffect.Read)]
    [InlineData("GET", "/api/status", RouteEffect.Read)]
    [InlineData("POST", "/api/address/utxos", RouteEffect.Read)]
    [InlineData("POST", "/api/tx/decode", RouteEffect.Read)]
    [InlineData("GET", "/api/wallet/newaddress", RouteEffect.Change)]
    [InlineData("POST", "/api/wallet/send", RouteEffect.Change)]
    [InlineData("POST", "/api/tx/broadcast", RouteEffect.Change)]
    [InlineData("GET", "/api/keys/dump/{address}", RouteEffect.Change)]
    [InlineData("POST", "/api/keys/import/privkey", RouteEffect.Change)]
    [InlineData("POST", "/api/digidollar/mint", RouteEffect.Change)]
    [InlineData("POST", "/api/util/stop", RouteEffect.Change)]
    public void Effect_IsDecidedByRoute_NotByMethod(string method, string template, RouteEffect effect)
    {
        Assert.Equal(effect, ConsoleRouteCatalog.EffectOf(method, template));
    }

    [Theory]
    [InlineData("GET", "/api/never/heard/of/it")]
    [InlineData(null, "/api/blockchain/info")]
    [InlineData("GET", null)]
    public void UnknownRoutes_CountAsChange(string? method, string? template)
    {
        Assert.Equal(RouteEffect.Change, ConsoleRouteCatalog.EffectOf(method, template));
    }

    [Fact]
    public void Key_IgnoresRouteConstraintsAndCase()
    {
        Assert.Equal(ConsoleRouteCatalog.KeyOf("get", "/api/Blockchain/blockhash/{height:int}"),
                     ConsoleRouteCatalog.KeyOf("GET", "/api/blockchain/blockhash/{height}"));
    }

    [Fact]
    public void PostReads_ThatTakeABody_HaveAnExample()
    {
        var postReads = ConsoleRouteCatalog.Routes.Where(r => r.Method == "POST" && r.Effect == RouteEffect.Read);
        Assert.All(postReads, r => Assert.False(string.IsNullOrWhiteSpace(r.ExampleBody), $"{r.Key} has no example"));
    }
}
