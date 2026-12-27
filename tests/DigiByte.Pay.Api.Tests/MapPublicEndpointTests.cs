using System.Net;
using System.Text.Json;
using DigiByte.Pay.Api.Auth;
using DigiByte.Pay.Api.Data;
using DigiByte.Pay.Api.Services;
using DigiByte.Pay.Api.Services.Map;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace DigiByte.Pay.Api.Tests;

/// <summary>What visitors get from the merchant map (specs/048 contracts/api.md, FR-001 to FR-021, FR-039).</summary>
public class MapPublicEndpointTests
{
    private const string Map = "/v1/pay/public/map";
    private static readonly string[] ItemFields = ["approx", "cat", "cc", "dd", "dgb", "hours", "id", "kind", "lat", "lon", "name", "new", "paid", "tz"];

    private static async Task Open(MapTestHost host, bool open = true) =>
        Assert.Equal(HttpStatusCode.OK, (await host.Send(HttpMethod.Put, "/v1/pay/operator/map/open", (await host.Operator()).Token, new { open })).Status);

    private static Task<(HttpStatusCode Status, JsonElement Body, string Text)> Get(MapTestHost host, string path, string? token = null) =>
        host.Send(HttpMethod.Get, Map + path, token);

    private static string[] Fields(JsonElement e) => [.. e.EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal)];

    [Fact]
    public async Task A_closed_map_gives_nothing_away_except_to_an_operator()
    {
        await using var host = new MapTestHost();
        var shop = await host.Merchant();
        await host.Put(shop, MapTestHost.Listing());
        var id = (await host.Row(shop)).Id;
        string[] routes = ["/listings", $"/listings/{id}", "/listings/lst_unknown", "/places?q=Berlin", "/places"];

        async Task AssertClosed()
        {
            Assert.Equal("""{"open":false}""", (await Get(host, "/status")).Text);
            foreach (var token in new[] { null, shop.Token, shop.ApiKey, (await host.Operator()).ApiKey, "dps_wrong_token" })
                foreach (var route in routes)
                {
                    var answer = await Get(host, route, token);
                    Assert.Equal((HttpStatusCode.NotFound, """{"error":"map_closed"}"""), (answer.Status, answer.Text));
                }
        }

        await AssertClosed();
        var op = (await host.Operator()).Token;
        Assert.Equal(1, (await Get(host, "/listings", op)).Body.GetProperty("stores").GetInt32());
        Assert.Equal(HttpStatusCode.OK, (await Get(host, $"/listings/{id}", op)).Status);
        Assert.Equal(HttpStatusCode.OK, (await Get(host, "/places?q=Berlin", op)).Status);
        Assert.Equal("""{"open":false}""", (await Get(host, "/status", op)).Text);

        await Open(host);
        Assert.Equal("""{"open":true}""", (await Get(host, "/status")).Text);
        Assert.Equal(HttpStatusCode.OK, (await Get(host, "/listings")).Status);
        Assert.Equal(HttpStatusCode.OK, (await Get(host, $"/listings/{id}")).Status);

        await Open(host, false);
        await AssertClosed();
    }

    [Fact]
    public async Task Answers_hold_the_published_fields_and_no_others()
    {
        await using var host = new MapTestHost();
        var shop = await host.Merchant();
        await host.Put(shop, MapTestHost.Listing(change: l =>
        {
            l["description"] = "Coffee and cake";
            l["website"] = "https://example.org/";
            l["phone"] = "+49 30 1234";
            l["hours"] = new { mon = new[] { "09:00-17:00" } };
            l["timeZone"] = "Europe/Berlin";
        }));
        await Open(host);

        var list = (await Get(host, "/listings")).Body;
        Assert.Equal(["builtAt", "countries", "items", "stores"], Fields(list));
        Assert.Equal((1, 1), (list.GetProperty("stores").GetInt32(), list.GetProperty("countries").GetInt32()));
        var item = Assert.Single(list.GetProperty("items").EnumerateArray());
        Assert.Equal(ItemFields, Fields(item));
        Assert.Equal(("store", "Corner Cafe", "food", "DE", true, false, false, true),
            (item.GetProperty("kind").GetString(), item.GetProperty("name").GetString(), item.GetProperty("cat").GetString(), item.GetProperty("cc").GetString(),
             item.GetProperty("dgb").GetBoolean(), item.GetProperty("dd").GetBoolean(), item.GetProperty("paid").GetBoolean(), item.GetProperty("new").GetBoolean()));
        Assert.Equal("09:00-17:00", item.GetProperty("hours").GetProperty("mon")[0].GetString());

        var one = await Get(host, $"/listings/{item.GetProperty("id").GetString()}");
        Assert.Equal([.. ItemFields.Concat(["address", "description", "payUrl", "phone", "website"]).Order(StringComparer.Ordinal)], Fields(one.Body));
        Assert.Equal("Teststrasse 12, Berlin", one.Body.GetProperty("address").GetString());
        Assert.Equal(JsonValueKind.Null, one.Body.GetProperty("payUrl").ValueKind);
        foreach (var secret in new[] { shop.StoreId, shop.Id })
            Assert.DoesNotContain(secret, list.GetRawText() + one.Text);
    }

    [Fact]
    public async Task Currencies_and_the_pay_link_follow_the_stores_settings()
    {
        await using var host = new MapTestHost(new Dictionary<string, string?> { ["DigiPay:DdSurfacesEnabled"] = "true" });
        var shop = await host.Merchant();
        await host.Put(shop, MapTestHost.Listing());
        await Open(host);
        var path = $"/listings/{(await host.Row(shop)).Id}";
        Task Store(Action<PayStore> change) => host.Factory.WithDb(async db =>
        {
            change(db.Stores.Single(s => s.Id == shop.StoreId));
            await db.SaveChangesAsync();
        });
        async Task<(bool Dgb, bool Dd, string? Pay)> Shown()
        {
            var b = (await Get(host, path)).Body;
            return (b.GetProperty("dgb").GetBoolean(), b.GetProperty("dd").GetBoolean(), b.GetProperty("payUrl").GetString());
        }

        Assert.Equal((true, false, null), await Shown());
        await Store(s => { s.DigiDollarEnabled = true; s.DdAccountKey = "key"; s.Xpub = "xpub"; s.PayPageEnabled = true; });
        Assert.Equal((true, true, $"/pay/store/{shop.StoreId}"), await Shown());
        await Store(s => { s.DigiDollarEnabled = false; s.PayPageEnabled = false; });
        Assert.Equal((true, false, null), await Shown());
        await Store(s => { s.PayPageEnabled = true; s.Xpub = null; });
        Assert.Equal((true, false, null), await Shown());
    }

    [Fact]
    public async Task Only_public_listings_are_there_and_the_rest_all_look_the_same()
    {
        await using var host = new MapTestHost();
        var shown = await host.Merchant();
        await host.Put(shown, MapTestHost.Listing(change: l => l["name"] = "Shown"));
        var gone = new List<string>();
        async Task Add(Func<MapAccount, Task> remove, bool publish = true)
        {
            var shop = await host.Merchant();
            await host.Put(shop, MapTestHost.Listing(publish, l => l["name"] = "Gone"));
            gone.Add((await host.Row(shop)).Id);
            await remove(shop);
        }
        Func<MapAccount, Task> Change(Action<PayStore> change) => shop => host.Factory.WithDb(async db =>
        {
            change(db.Stores.Single(s => s.Id == shop.StoreId));
            await db.SaveChangesAsync();
        });
        await Add(_ => Task.CompletedTask, publish: false);
        await Add(shop => host.Send(HttpMethod.Delete, MapTestHost.Url(shop), shop.Token));
        await Add(shop => host.Act(shop, "hide", "Not a shop"));
        await Add(Change(s => s.Network = "testnet"));
        await Add(Change(s => s.ReceiveAddress = s.Xpub = null));
        await Add(shop => host.Factory.WithDb(async db =>
        {
            db.MapListings.Single(l => l.StoreId == shop.StoreId).LapsedAt = DateTime.UtcNow;
            await db.SaveChangesAsync();
        }));
        await Open(host);

        var list = (await Get(host, "/listings")).Body;
        Assert.Equal("Shown", Assert.Single(list.GetProperty("items").EnumerateArray()).GetProperty("name").GetString());
        foreach (var id in gone.Append("lst_never"))
        {
            var answer = await Get(host, $"/listings/{id}");
            Assert.Equal((HttpStatusCode.NotFound, """{"error":"not_found"}"""), (answer.Status, answer.Text));
        }
    }

    [Fact]
    public async Task An_unchanged_list_is_not_sent_twice()
    {
        await using var host = new MapTestHost();
        await host.Put(await host.Merchant(), MapTestHost.Listing());
        await Open(host);
        using var first = await host.Client.GetAsync($"{Map}/listings");
        using var again = new HttpRequestMessage(HttpMethod.Get, $"{Map}/listings");
        again.Headers.IfNoneMatch.Add(first.Headers.ETag!);
        using var second = await host.Client.SendAsync(again);
        Assert.Equal((HttpStatusCode.NotModified, 0), (second.StatusCode, (await second.Content.ReadAsByteArrayAsync()).Length));
    }

    [Fact]
    public async Task The_list_is_rebuilt_after_a_minute_and_new_wears_off_after_30_days()
    {
        await using var host = new MapTestHost();
        var shop = await host.Merchant();
        await host.Put(shop, MapTestHost.Listing());
        await Open(host);
        var clock = new Clock();
        var snapshot = new MapSnapshot(host.Factory.Services.GetRequiredService<IServiceScopeFactory>(), clock);
        async Task<JsonElement> Items() => JsonDocument.Parse((await snapshot.GetAsync(default)).Json).RootElement.GetProperty("items");

        var before = await snapshot.GetAsync(default);
        Assert.True((await Items())[0].GetProperty("new").GetBoolean());
        clock.Now += TimeSpan.FromSeconds(61);
        Assert.Same(before, await snapshot.GetAsync(default));

        await host.Act(shop, "hide", "Not a shop");
        clock.Now += TimeSpan.FromSeconds(59);
        Assert.Equal(1, (await Items()).GetArrayLength());
        clock.Now += TimeSpan.FromSeconds(2);
        Assert.Equal(0, (await Items()).GetArrayLength());

        await host.Act(shop, "restore");
        clock.Now += TimeSpan.FromDays(31);
        Assert.False((await Items())[0].GetProperty("new").GetBoolean());
    }

    [Fact]
    public async Task Towns_are_found_with_a_limit_per_visitor_and_nothing_typed_is_logged()
    {
        await using var host = new MapTestHost();
        var log = new Lines();
        host.Factory.Services.GetRequiredService<ILoggerFactory>().AddProvider(log);
        await Open(host);

        var found = (await Get(host, "/places?q=Berl%C3%ADn")).Body;
        Assert.InRange(found.GetArrayLength(), 1, 8);
        Assert.Equal(["cc", "lat", "lon", "name", "region", "tz"], Fields(found[0]));
        Assert.Equal(("Berlin", "DE"), (found[0].GetProperty("name").GetString(), found[0].GetProperty("cc").GetString()));
        foreach (var bad in new[] { "/places", "/places?q=a", $"/places?q={new string('a', 61)}" })
            Assert.Equal(HttpStatusCode.BadRequest, (await Get(host, bad)).Status);

        for (var i = 4; i < 60; i++) Assert.Equal(HttpStatusCode.OK, (await Get(host, "/places?q=Zanzibar")).Status);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await Get(host, "/places?q=Zanzibar")).Status);
        Assert.Equal(HttpStatusCode.OK, (await Get(host, "/listings")).Status);
        Assert.NotEmpty(log.Written);
        Assert.DoesNotContain(log.Written, l => l.Contains("Zanzibar", StringComparison.OrdinalIgnoreCase));
    }

    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now = DateTimeOffset.UtcNow;
        public override DateTimeOffset GetUtcNow() => Now;
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => Now.Ticks;
    }

    private sealed class Lines : ILoggerProvider, ILogger
    {
        public readonly System.Collections.Concurrent.ConcurrentQueue<string> Written = new();
        public ILogger CreateLogger(string category) => this;
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel level) => true;
        public void Log<TState>(LogLevel level, EventId id, TState state, Exception? ex, Func<TState, Exception?, string> format) => Written.Enqueue(format(state, ex));
        public void Dispose() { }
    }
}
