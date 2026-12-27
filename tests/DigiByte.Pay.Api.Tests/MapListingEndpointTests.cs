using System.Net;
using System.Text.Json;
using DigiByte.Pay.Api.Data;
using DigiByte.Pay.Api.Services.Map;
using Microsoft.EntityFrameworkCore;

namespace DigiByte.Pay.Api.Tests;

/// <summary>A merchant's own listing on the map (specs/048 contracts/api.md, "Merchant").</summary>
public class MapListingEndpointTests
{
    [Fact]
    public async Task A_store_is_unlisted_until_its_merchant_publishes_it()
    {
        await using var host = new MapTestHost();
        var shop = await host.Merchant();

        var start = (await host.Get(shop)).Body;
        Assert.Equal("draft", start.GetProperty("state").GetString());
        Assert.Equal("Test Shop", start.GetProperty("listing").GetProperty("name").GetString());
        Assert.False(start.GetProperty("mapOpen").GetBoolean());
        Assert.True(start.GetProperty("dgb").GetBoolean());
        Assert.False(start.GetProperty("dd").GetBoolean());

        Assert.Equal("draft", (await host.Put(shop, MapTestHost.Listing(publish: false))).Body.GetProperty("state").GetString());
        Assert.False(await host.IsPublic(shop));

        var published = await host.Put(shop, MapTestHost.Listing());
        Assert.Equal(HttpStatusCode.OK, published.Status);
        Assert.Equal("published", published.Body.GetProperty("state").GetString());
        Assert.StartsWith("lst_", published.Body.GetProperty("listing").GetProperty("id").GetString());
        Assert.True(await host.IsPublic(shop));

        // Saving again without "publish" keeps it public.
        await host.Put(shop, MapTestHost.Listing(publish: false, l => l["description"] = "New"));
        Assert.True(await host.IsPublic(shop));
        Assert.Equal("New", (await host.Get(shop)).Body.GetProperty("listing").GetProperty("description").GetString());
    }

    [Fact]
    public async Task Only_the_owner_reaches_it()
    {
        await using var host = new MapTestHost();
        var shop = await host.Merchant();
        var other = await host.Merchant();
        await host.Put(shop, MapTestHost.Listing());

        foreach (var (method, rest) in new[] { (HttpMethod.Get, ""), (HttpMethod.Put, ""), (HttpMethod.Delete, ""), (HttpMethod.Post, "/confirm"), (HttpMethod.Post, "/request-review") })
        {
            var body = method == HttpMethod.Put ? MapTestHost.Listing(change: l => l["name"] = "Taken over") : null;
            Assert.Equal(HttpStatusCode.NotFound, (await host.Send(method, MapTestHost.Url(shop, rest), other.Token, body)).Status);
            Assert.Equal(HttpStatusCode.Unauthorized, (await host.Send(method, MapTestHost.Url(shop, rest), null, body)).Status);
        }
        Assert.Equal("Corner Cafe", (await host.Row(shop)).Name);
        Assert.Equal(HttpStatusCode.OK, (await host.Send(HttpMethod.Get, MapTestHost.Url(shop), shop.ApiKey)).Status);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Tablet_keys_are_refused_with_or_without_a_store(bool bound)
    {
        await using var host = new MapTestHost();
        var shop = await host.Merchant();
        await host.Factory.WithDb(async db =>
        {
            var key = await db.ApiKeys.FirstAsync(k => k.MerchantId == shop.Id);
            key.Kind = ApiKeyKind.Pos;
            key.StoreId = bound ? shop.StoreId : null;
            await db.SaveChangesAsync();
        });
        Assert.Equal(HttpStatusCode.Forbidden, (await host.Send(HttpMethod.Get, MapTestHost.Url(shop), shop.ApiKey)).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await host.Send(HttpMethod.Put, MapTestHost.Url(shop), shop.ApiKey, MapTestHost.Listing())).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await host.Send(HttpMethod.Post, "/v1/pay/map/near", shop.ApiKey, new { lat = 1, lon = 1 })).Status);
    }

    [Theory]
    [InlineData("testnet", true, "testnet")]
    [InlineData("mainnet", false, "no_receive")]
    public async Task A_store_that_cant_be_paid_on_mainnet_cant_be_published(string network, bool receives, string blocker)
    {
        await using var host = new MapTestHost();
        var shop = await host.Merchant();
        await host.Factory.WithDb(async db =>
        {
            var store = await db.Stores.FirstAsync(s => s.Id == shop.StoreId);
            store.Network = network;
            if (!receives) store.ReceiveAddress = store.Xpub = null;
            await db.SaveChangesAsync();
        });
        var refused = await host.Put(shop, MapTestHost.Listing());
        Assert.Equal((HttpStatusCode.Conflict, "not_eligible"), (refused.Status, refused.Body.GetProperty("error").GetString()));
        Assert.Equal(HttpStatusCode.OK, (await host.Put(shop, MapTestHost.Listing(publish: false))).Status);
        Assert.Equal([blocker], (await host.Get(shop)).Body.GetProperty("blockers").EnumerateArray().Select(b => b.GetString()!));
    }

    [Fact]
    public async Task A_bad_field_is_named_and_nothing_is_saved()
    {
        await using var host = new MapTestHost();
        var shop = await host.Merchant();
        var bad = await host.Put(shop, MapTestHost.Listing(change: l => l["website"] = "http://example.org"));
        Assert.Equal(HttpStatusCode.BadRequest, bad.Status);
        Assert.Equal(("invalid_field", "website"), (bad.Body.GetProperty("error").GetString(), bad.Body.GetProperty("field").GetString()));
        Assert.Equal(JsonValueKind.Null, (await host.Get(shop)).Body.GetProperty("listing").GetProperty("category").ValueKind);

        // A listing that is public must stay complete, also when it is only saved.
        await host.Put(shop, MapTestHost.Listing());
        Assert.Equal("address", (await host.Put(shop, MapTestHost.Listing(publish: false, l => l["address"] = null))).Body.GetProperty("field").GetString());
    }

    [Fact]
    public async Task An_approximate_listing_shows_the_centre_of_its_area_and_nothing_gives_the_place_away()
    {
        await using var host = new MapTestHost();
        var shop = await host.Merchant();
        const string Home = "Geheimweg 7";
        await host.Put(shop, MapTestHost.Listing(change: l => { l["approximate"] = true; l["address"] = Home; }));

        var row = await host.Row(shop);
        var centre = AreaGrid.CentreOf(52.52437, 13.41053);
        Assert.Equal((centre.Lat, centre.Lon), (row.PublicLat, row.PublicLon));
        Assert.StartsWith("Near ", row.PublicAddress);
        Assert.Equal(Home, row.Address);

        // The merchant sees their own, the operator doesn't, and no record keeps it.
        Assert.Contains(Home, (await host.Get(shop)).Text);
        var seenByOperator = (await host.Queue()).GetRawText();
        await host.Send(HttpMethod.Delete, MapTestHost.Url(shop), shop.Token);
        await host.Factory.WithDb(async db =>
        {
            var audit = JsonSerializer.Serialize(await db.AuditEvents.Where(a => a.Action.StartsWith("map.")).ToListAsync());
            Assert.Contains("map.publish", audit);
            foreach (var text in new[] { seenByOperator, audit })
                foreach (var secret in new[] { Home, "52.52437", "13.41053" })
                    Assert.DoesNotContain(secret, text);
        });

        // Switching an exact listing to approximate leaves nothing exact in the public fields.
        await host.Put(shop, MapTestHost.Listing());
        await host.Put(shop, MapTestHost.Listing(change: l => l["approximate"] = true));
        row = await host.Row(shop);
        Assert.Equal((centre.Lat, centre.Lon), (row.PublicLat, row.PublicLon));
        Assert.DoesNotContain("Teststrasse", row.PublicAddress);
    }

    [Fact]
    public async Task Taking_it_off_clears_everything_that_was_entered()
    {
        await using var host = new MapTestHost();
        var shop = await host.Merchant();
        await host.Put(shop, MapTestHost.Listing(change: l => { l["phone"] = "123"; l["description"] = "Text"; l["website"] = "https://example.org"; }));
        Assert.Equal(HttpStatusCode.NoContent, (await host.Send(HttpMethod.Delete, MapTestHost.Url(shop), shop.Token)).Status);

        Assert.False(await host.IsPublic(shop));
        var row = await host.Row(shop);
        Assert.Equal((null, null, null, null, null), (row.Address, row.PublicAddress, row.Phone, row.Description, row.Website));
        Assert.Equal((null, null, null, null, ""), (row.Lat, row.Lon, row.PublicLat, row.PublicLon, row.Name));
        Assert.Equal("Test Shop", (await host.Get(shop)).Body.GetProperty("listing").GetProperty("name").GetString());
        Assert.Equal(HttpStatusCode.NoContent, (await host.Send(HttpMethod.Delete, MapTestHost.Url(shop), shop.Token)).Status);
    }

    [Fact]
    public async Task Deleting_the_store_deletes_its_listing_but_not_the_operators_record()
    {
        await using var host = new MapTestHost();
        var shop = await host.Merchant();
        await host.Send(HttpMethod.Post, "/v1/pay/stores", shop.Token, new { name = "Second" });
        await host.Put(shop, MapTestHost.Listing());
        await host.Act(shop, "hide", "Not a shop");
        Assert.Equal(HttpStatusCode.OK, (await host.Send(HttpMethod.Delete, $"/v1/pay/stores/{shop.StoreId}", shop.Token)).Status);
        await host.Factory.WithDb(async db =>
        {
            Assert.Empty(await db.MapListings.ToListAsync());
            Assert.Equal("hide", (await db.MapOperatorActions.SingleAsync()).Action);
        });
    }

    [Fact]
    public async Task Confirming_restarts_the_clock_and_brings_a_lapsed_listing_back()
    {
        await using var host = new MapTestHost();
        var shop = await host.Merchant();
        Assert.Equal("not_published", (await host.Send(HttpMethod.Post, MapTestHost.Url(shop, "/confirm"), shop.Token)).Body.GetProperty("error").GetString());
        await host.Put(shop, MapTestHost.Listing());
        Assert.False((await host.Get(shop)).Body.GetProperty("confirmDue").GetBoolean());

        var old = DateTime.UtcNow.AddMonths(-7);
        await host.Factory.WithDb(db => db.MapListings.ExecuteUpdateAsync(s => s.SetProperty(l => l.PublishedAt, old).SetProperty(l => l.ConfirmedAt, old)));
        Assert.True((await host.Get(shop)).Body.GetProperty("confirmDue").GetBoolean());
        Assert.False((await host.Send(HttpMethod.Post, MapTestHost.Url(shop, "/confirm"), shop.Token)).Body.GetProperty("confirmDue").GetBoolean());

        await host.Factory.WithDb(db => db.MapListings.ExecuteUpdateAsync(s => s.SetProperty(l => l.LapsedAt, old)));
        Assert.Equal("lapsed", (await host.Get(shop)).Body.GetProperty("state").GetString());
        Assert.False(await host.IsPublic(shop));
        await host.Send(HttpMethod.Post, MapTestHost.Url(shop, "/confirm"), shop.Token);
        Assert.True(await host.IsPublic(shop));
    }

    [Fact]
    public async Task A_pin_gives_country_time_zone_and_area_and_towns_are_found()
    {
        await using var host = new MapTestHost();
        var shop = await host.Merchant();
        var near = (await host.Send(HttpMethod.Post, "/v1/pay/map/near", shop.Token, new { lat = 52.52437, lon = 13.41053 })).Body;
        Assert.Equal(("DE", "Europe/Berlin"), (near.GetProperty("country").GetString(), near.GetProperty("timeZone").GetString()));
        Assert.Equal(AreaGrid.CentreOf(52.52437, 13.41053).Lat, near.GetProperty("areaLat").GetDouble());
        Assert.Contains("Europe/Berlin", near.GetProperty("timeZones").EnumerateArray().Select(z => z.GetString()));
        Assert.Equal("Europe/Warsaw", (await host.Send(HttpMethod.Post, "/v1/pay/map/near", shop.Token, new { lat = 52.52, lon = 13.41, country = "PL" })).Body.GetProperty("timeZone").GetString());
        Assert.Equal(HttpStatusCode.BadRequest, (await host.Send(HttpMethod.Post, "/v1/pay/map/near", shop.Token, new { lat = 91, lon = 1 })).Status);

        var towns = (await host.Send(HttpMethod.Post, "/v1/pay/map/find-town", shop.Token, new { q = "münchen" })).Body;
        Assert.Equal("Munich", towns[0].GetProperty("name").GetString());
        Assert.Equal(HttpStatusCode.BadRequest, (await host.Send(HttpMethod.Post, "/v1/pay/map/find-town", shop.Token, new { q = "m" })).Status);
        Assert.Equal(HttpStatusCode.Unauthorized, (await host.Send(HttpMethod.Post, "/v1/pay/map/find-town", null, new { q = "munich" })).Status);
    }

    [Fact]
    public async Task The_map_routes_are_not_in_the_public_api_description()
    {
        await using var host = new MapTestHost();
        var description = (await host.Send(HttpMethod.Get, "/openapi/v1.json", null)).Text;
        Assert.Contains("/v1/pay/stores", description);
        Assert.DoesNotContain("map-listing", description);
        Assert.DoesNotContain("operator", description);
    }
}
