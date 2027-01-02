using System.Net;
using System.Text.Json;
using DigiByte.Pay.Api.Data;
using DigiByte.Pay.Api.Services.Map;
using Microsoft.EntityFrameworkCore;

namespace DigiByte.Pay.Api.Tests;

/// <summary>specs/048 T066: what operators do with suggested places, and an owner's listing taking over (FR-024, FR-032, FR-033, FR-036).</summary>
public class MapPlaceReviewTests : IAsyncLifetime
{
    private const double Lat = 52.52437, Lon = 13.41053;
    private readonly MapTestHost host = new();

    public async Task InitializeAsync() => await host.Send(HttpMethod.Put, "/v1/pay/operator/map/open", (await host.Operator()).Token, new { open = true });
    public async Task DisposeAsync() => await host.DisposeAsync();

    private Task Add(string id, string name = "Blue Note Records", string status = "waiting", double? lat = null, double? lon = null, DateTime? checkedAt = null) => host.Factory.WithDb(async db =>
    {
        db.MapPlaces.Add(new MapPlace
        {
            Id = id, Name = name, Category = "shopping", Country = "DE", Address = "Example Street 5, Berlin", Town = "Berlin", TownLat = Lat, TownLon = Lon, Lat = lat, Lon = lon,
            AcceptsDgb = true, Website = "https://example.org/", ProofUrl = "https://example.org/secret-proof", Status = status,
            CheckedAt = checkedAt ?? (status == "waiting" ? null : DateTime.UtcNow),
        });
        await db.SaveChangesAsync();
    });

    private async Task<MapPlace> Row(string id)
    {
        MapPlace? row = null;
        await host.Factory.WithDb(async db => row = await db.MapPlaces.AsNoTracking().SingleAsync(p => p.Id == id));
        return row!;
    }

    /// <summary>Acts as the operator on the place as it stands now.</summary>
    private async Task<(HttpStatusCode Status, JsonElement Body, string Text)> Act(string id, string action, params (string Field, object? Value)[] fields)
    {
        var body = new Dictionary<string, object?> { ["version"] = (await Row(id)).Version };
        foreach (var (field, value) in fields) body[field] = value;
        return await host.Send(HttpMethod.Post, $"/v1/pay/operator/map/places/{id}/{action}", (await host.Operator()).Token, body);
    }

    private static readonly (string, object?)[] Pin = [("lat", Lat), ("lon", Lon)];
    private async Task<(HttpStatusCode Status, JsonElement Body, string Text)> Card(string id) => await host.Send(HttpMethod.Get, $"/v1/pay/public/map/listings/{id}", null);
    private async Task<bool> OnMap(string id) => (await Card(id)).Status == HttpStatusCode.OK;

    private async Task<List<(string Action, string? Target, string? Reason)>> Recorded()
    {
        List<(string, string?, string?)> all = [];
        await host.Factory.WithDb(async db => all = (await db.MapOperatorActions.AsNoTracking().Where(a => a.Action != "open_map").OrderBy(a => a.CreatedAt).ToListAsync()).ConvertAll(a => (a.Action, a.TargetId, a.Reason)));
        return all;
    }

    [Fact]
    public async Task Approving_needs_a_pin_and_puts_it_on_the_map_with_corrections()
    {
        await Add("plc_a");
        Assert.False(await OnMap("plc_a"));
        foreach (var fields in new (string, object?)[][] { [], [("lat", Lat)], [("lat", 91), ("lon", 0)] })
            Assert.Equal((HttpStatusCode.BadRequest, """{"error":"invalid_field","field":"location"}"""), (await Act("plc_a", "approve", fields)) is var r ? (r.Status, r.Text) : default);
        Assert.Equal((HttpStatusCode.BadRequest, """{"error":"invalid_field","field":"currency"}"""), (await Act("plc_a", "approve", [.. Pin, ("dgb", false)])) is var c ? (c.Status, c.Text) : default);
        Assert.False(await OnMap("plc_a"));

        var approved = await Act("plc_a", "approve", ("lat", 52.5243712345), ("lon", Lon), ("name", " Blue Note "), ("website", ""), ("dd", true));
        Assert.Equal(HttpStatusCode.OK, approved.Status);
        var card = (await Card("plc_a")).Body;
        Assert.Equal(("place", "Blue Note", 52.52437, true, true, false), (card.GetProperty("kind").GetString(), card.GetProperty("name").GetString(), card.GetProperty("lat").GetDouble(),
            card.GetProperty("dgb").GetBoolean(), card.GetProperty("dd").GetBoolean(), card.GetProperty("paid").GetBoolean()));
        Assert.Equal(JsonValueKind.Null, card.GetProperty("website").ValueKind);
        // The whole card: no payment link, no proof link, nothing about the suggestion.
        Assert.Equal(["address", "approx", "cat", "cc", "checkedAt", "dd", "dgb", "id", "kind", "lat", "logo", "lon", "name", "new", "paid", "photo", "website"], card.EnumerateObject().Select(p => p.Name).Order());
        var list = await host.Send(HttpMethod.Get, "/v1/pay/public/map/listings", null);
        Assert.Contains("plc_a", list.Text);
        Assert.DoesNotContain("secret-proof", list.Text);

        // Correcting it later is recorded as that, and counts as a check.
        Assert.Equal(HttpStatusCode.OK, (await Act("plc_a", "approve", [.. Pin, ("name", "Blue Note Berlin")])).Status);
        Assert.Equal([("approve", "plc_a", null), ("correct", "plc_a", null)], await Recorded());
    }

    [Fact]
    public async Task Rejecting_and_removing_need_a_reason()
    {
        await Add("plc_a");
        await Add("plc_b", "Other Shop", "approved", Lat, Lon);
        foreach (var (id, action) in new[] { ("plc_a", "reject"), ("plc_b", "remove") })
        {
            Assert.Equal((HttpStatusCode.BadRequest, """{"error":"invalid_field","field":"reason"}"""), (await Act(id, action, ("reason", " "))) is var r ? (r.Status, r.Text) : default);
            Assert.Equal(HttpStatusCode.OK, (await Act(id, action, ("reason", "Proof doesn't show it"))).Status);
        }
        Assert.Equal(("rejected", true), (await Row("plc_a")) is var a ? (a.Status, a.RejectedAt is not null) : default);
        Assert.Equal("removed", (await Row("plc_b")).Status);
        Assert.False(await OnMap("plc_b"));
        Assert.Equal([("reject", "plc_a", "Proof doesn't show it"), ("remove", "plc_b", "Proof doesn't show it")], await Recorded());
    }

    [Theory]
    [InlineData("waiting", "remove")]
    [InlineData("waiting", "recheck")]
    [InlineData("approved", "reject")]
    [InlineData("rejected", "approve")]
    [InlineData("removed", "approve")]
    [InlineData("removed", "recheck")]
    [InlineData("replaced", "approve")]
    public async Task What_does_not_fit_the_status_is_refused(string status, string action)
    {
        await Add("plc_a", status: status, lat: Lat, lon: Lon);
        Assert.Equal((HttpStatusCode.Conflict, """{"error":"wrong_status"}"""), (await Act("plc_a", action, [.. Pin, ("reason", "x")])) is var r ? (r.Status, r.Text) : default);
        Assert.Equal(status, (await Row("plc_a")).Status);
    }

    [Fact]
    public async Task A_similar_place_within_200_metres_must_be_confirmed()
    {
        await Add("plc_near", status: "approved", lat: Lat + 0.0015, lon: Lon);
        await Add("plc_a", "Blue Note");
        var (status, body, _) = await Act("plc_a", "approve", Pin);
        Assert.Equal((HttpStatusCode.Conflict, "maybe_same", "plc_near"), (status, body.GetProperty("error").GetString(), body.GetProperty("matches")[0].GetProperty("id").GetString()));
        Assert.Equal("waiting", (await Row("plc_a")).Status);
        Assert.Equal(HttpStatusCode.OK, (await Act("plc_a", "approve", [.. Pin, ("sameAsChecked", true)])).Status);

        // Further away, or with another name, nothing is asked.
        await Add("plc_b", "Blue Note");
        Assert.Equal(HttpStatusCode.OK, (await Act("plc_b", "approve", ("lat", Lat - 0.004), ("lon", Lon))).Status);
        await Add("plc_c", "Flower Shop");
        Assert.Equal(HttpStatusCode.OK, (await Act("plc_c", "approve", Pin)).Status);
    }

    [Fact]
    public async Task Operators_see_what_may_be_the_same_also_what_was_removed_and_why()
    {
        await Add("plc_gone", status: "approved", lat: Lat, lon: Lon);
        await Act("plc_gone", "remove", ("reason", "The owner asked for it"));
        var hidden = await host.Merchant();
        await host.Put(hidden, MapTestHost.Listing(change: b => b["name"] = "Blue Note Records"));
        await host.Act(hidden, "hide", "Fake");
        await Add("plc_other", "Flower Shop");
        await Add("plc_a");
        var queue = await host.Queue();
        Assert.Equal(2, queue.GetProperty("counts").GetProperty("suggestions").GetInt32());
        var item = queue.GetProperty("suggestions").EnumerateArray().Single(p => p.GetProperty("id").GetString() == "plc_a");
        Assert.Equal("https://example.org/secret-proof", item.GetProperty("proofUrl").GetString());
        Assert.Equal([("removed", "The owner asked for it"), ("hidden", null)], item.GetProperty("similar").EnumerateArray()
            .Select(s => (s.GetProperty("state").GetString(), s.GetProperty("reason").GetString())).OrderByDescending(s => s.Item1));
        // And again when the pin is there.
        Assert.Equal(2, (await Act("plc_a", "approve", Pin)).Body.GetProperty("matches").GetArrayLength());
    }

    /// <summary>Approving the same business with its street address would give away what its merchant keeps private (FR-017).</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_store_that_shows_only_its_area_is_found_from_anywhere_in_that_area(bool isHidden)
    {
        var (cellLat, cellLon) = AreaGrid.CentreOf(Lat, Lon);
        // Close to the corner of the cell, much further than 200 metres from the point the store shows.
        var (lat, lon) = (cellLat + 0.0049, cellLon + 0.0079);
        Assert.Equal((cellLat, cellLon), AreaGrid.CentreOf(lat, lon));
        Assert.InRange(PlaceMatcher.Km(lat, lon, cellLat, cellLon), 0.7, PlaceMatcher.AreaKm);

        var home = await host.Merchant();
        await host.Put(home, MapTestHost.Listing(change: b => { b["name"] = "Blue Note Records"; b["approximate"] = true; b["address"] = "Secret Street 9, Berlin"; b["lat"] = lat; b["lon"] = lon; }));
        if (isHidden) await host.Act(home, "hide", "Fake");
        await Add("plc_a");
        var (status, body, text) = await Act("plc_a", "approve", ("lat", lat), ("lon", lon));
        Assert.Equal((HttpStatusCode.Conflict, "maybe_same"), (status, body.GetProperty("error").GetString()));
        Assert.Equal((true, isHidden ? "hidden" : "published"), body.GetProperty("matches")[0] is var m ? (m.GetProperty("approx").GetBoolean(), m.GetProperty("state").GetString()) : default);
        // Said to the operator without saying where it is.
        Assert.DoesNotContain("Secret Street", text);
        Assert.True((await host.Queue()).GetProperty("suggestions")[0].GetProperty("similar")[0].GetProperty("approx").GetBoolean());
        Assert.False(await OnMap("plc_a"));
    }

    [Fact]
    public async Task The_account_says_how_much_waits_only_to_an_operator()
    {
        async Task<int?> Waiting(string token) =>
            (await host.Send(HttpMethod.Get, "/v1/pay/me", token)).Body.GetProperty("mapWaiting") is { ValueKind: JsonValueKind.Number } n ? n.GetInt32() : null;
        var op = await host.Operator();
        Assert.Equal(0, await Waiting(op.Token));

        await Add("plc_a");
        await Add("plc_b", "Due Shop", "approved", Lat, Lon, DateTime.UtcNow.AddMonths(-6).AddDays(-1));
        await host.Send(HttpMethod.Post, "/v1/pay/public/map/reports", null, new { targetId = "plc_b", reason = "closed" });
        var shop = await host.Merchant();
        await host.Put(shop, MapTestHost.Listing());
        // A suggestion, a place due a check, a report and a listing to look over.
        Assert.Equal(4, await Waiting(op.Token));

        // Hidden is dealt with, until its merchant asks again.
        await host.Act(shop, "hide", "Fake");
        Assert.Equal(3, await Waiting(op.Token));
        await host.Send(HttpMethod.Post, MapTestHost.Url(shop, "/request-review"), shop.Token);
        Assert.Equal(4, await Waiting(op.Token));

        Assert.Null(await Waiting(shop.Token));
        Assert.Null(await Waiting(op.ApiKey));
    }

    [Fact]
    public async Task A_place_is_due_after_6_months_gone_after_30_more_days_and_a_check_brings_it_back()
    {
        var now = DateTime.UtcNow;
        await Add("plc_new", "New Shop", "approved", Lat, Lon, now.AddMonths(-6).AddDays(1));
        await Add("plc_due", "Due Shop", "approved", Lat, Lon, now.AddMonths(-6).AddDays(-1));
        await Add("plc_gone", "Gone Shop", "approved", Lat, Lon, now.AddDays(-30).AddMonths(-6).AddDays(-1));
        Assert.Equal((true, true, false), (await OnMap("plc_new"), await OnMap("plc_due"), await OnMap("plc_gone")));
        var due = (await host.Queue()).GetProperty("dueCheck").EnumerateArray().Select(p => (p.GetProperty("id").GetString(), p.GetProperty("onMap").GetBoolean()));
        Assert.Equal([("plc_gone", false), ("plc_due", true)], due);

        Assert.Equal(HttpStatusCode.OK, (await Act("plc_gone", "recheck")).Status);
        Assert.True(await OnMap("plc_gone"));
        Assert.Equal(1, (await host.Queue()).GetProperty("counts").GetProperty("dueCheck").GetInt32());
    }

    [Fact]
    public async Task An_operator_never_acts_on_what_they_have_not_seen()
    {
        await Add("plc_a");
        var op = (await host.Operator()).Token;
        const string url = "/v1/pay/operator/map/places/plc_a/approve";
        var stale = await host.Send(HttpMethod.Post, url, op, new { version = Guid.NewGuid(), lat = Lat, lon = Lon });
        Assert.Equal((HttpStatusCode.Conflict, "changed", "plc_a"), (stale.Status, stale.Body.GetProperty("error").GetString(), stale.Body.GetProperty("current").GetProperty("id").GetString()));
        Assert.Equal(HttpStatusCode.Conflict, (await host.Send(HttpMethod.Post, url, op)).Status);
        var version = (await Row("plc_a")).Version;
        var both = await Task.WhenAll(Enumerable.Range(0, 2).Select(_ => host.Send(HttpMethod.Post, url, op, new { version, lat = Lat, lon = Lon })));
        Assert.Single(both, r => r.Status == HttpStatusCode.OK);
        Assert.Single(await Recorded());
    }

    [Fact]
    public async Task Everyone_else_gets_an_empty_404()
    {
        await Add("plc_a");
        var shop = await host.Merchant();
        await host.Put(shop, MapTestHost.Listing());
        foreach (var token in new[] { null, shop.Token, shop.ApiKey, (await host.Operator()).ApiKey })
            foreach (var path in new[] { "places/plc_a/approve", "places/plc_a/reject", "places/plc_a/x", $"listings/{(await host.Row(shop)).Id}/replace-place" })
                Assert.Equal((HttpStatusCode.NotFound, ""), (await host.Send(HttpMethod.Post, $"/v1/pay/operator/map/{path}", token, "x")) is var r ? (r.Status, r.Text) : default);
        Assert.Equal("waiting", (await Row("plc_a")).Status);
    }

    [Fact]
    public async Task A_reported_place_comes_with_its_details()
    {
        await Add("plc_a", status: "approved", lat: Lat, lon: Lon);
        Assert.Equal(HttpStatusCode.Created, (await host.Send(HttpMethod.Post, "/v1/pay/public/map/reports", null, new { targetId = "plc_a", reason = "owner_removal" })).Status);
        var report = Assert.Single((await host.Queue()).GetProperty("reports").EnumerateArray());
        Assert.Equal((JsonValueKind.Null, "plc_a", true), (report.GetProperty("listing").ValueKind, report.GetProperty("place").GetProperty("id").GetString(), report.GetProperty("place").GetProperty("onMap").GetBoolean()));
        Assert.Equal(HttpStatusCode.OK, (await Act("plc_a", "remove", ("reason", "Owner asked"))).Status);
        Assert.Equal(HttpStatusCode.NoContent, (await host.Send(HttpMethod.Post, $"/v1/pay/operator/map/reports/{report.GetProperty("id").GetString()}/resolve", (await host.Operator()).Token, new { count = 1 })).Status);
    }

    // ----- The owner joins DigiPay -----

    private async Task<(HttpStatusCode Status, JsonElement Body, string Text)> Same(MapAccount who, string? placeId) =>
        await host.Send(HttpMethod.Post, MapTestHost.Url(who, "/same-place"), who.Token, new { placeId });

    [Fact]
    public async Task An_owners_listing_replaces_the_place_once_the_operator_agrees()
    {
        await Add("plc_a", "Corner Café", "approved", Lat + 0.01, Lon);
        await Add("plc_next", "Flower Shop", "approved", Lat + 0.001, Lon);
        await Add("plc_far", "Flower Stand", "approved", Lat + 0.01, Lon);
        var shop = await host.Merchant();
        await host.Put(shop, MapTestHost.Listing(publish: false));
        Assert.Equal(HttpStatusCode.Conflict, (await Same(shop, "plc_a")).Status);
        var published = await host.Put(shop, MapTestHost.Listing());
        // A similar name in the area, or right next to the pin.
        Assert.Equal([("plc_a", false), ("plc_next", false)], published.Body.GetProperty("samePlaces").EnumerateArray().Select(p => (p.GetProperty("id").GetString(), p.GetProperty("chosen").GetBoolean())));
        await host.Act(shop, "reviewed");

        foreach (var no in new[] { "plc_far", "plc_unknown" }) Assert.Equal(HttpStatusCode.NotFound, (await Same(shop, no)).Status);
        Assert.Equal(HttpStatusCode.Conflict, (await host.Act(shop, "replace-place")).Status);
        Assert.True((await Same(shop, "plc_a")).Body.GetProperty("samePlaces")[0].GetProperty("chosen").GetBoolean());
        // Saying so changes nothing for visitors, but puts it before the operator.
        Assert.True(await OnMap("plc_a"));
        var item = Assert.Single((await host.Queue()).GetProperty("toLookOver").EnumerateArray());
        Assert.Equal("plc_a", item.GetProperty("replaces").GetProperty("id").GetString());

        Assert.Equal(HttpStatusCode.OK, (await host.Act(shop, "replace-place")).Status);
        Assert.False(await OnMap("plc_a"));
        Assert.True(await host.IsPublic(shop));
        Assert.Equal("replaced", (await Row("plc_a")).Status);
        Assert.Null((await host.Row(shop)).ReplacesPlaceId);
        Assert.Equal(("replace", "plc_a", null), (await Recorded())[^1]);
    }

    [Fact]
    public async Task Looking_it_over_without_replacing_says_no_and_a_hidden_listing_replaces_nothing()
    {
        await Add("plc_a", "Corner Cafe", "approved", Lat, Lon);
        var shop = await host.Merchant();
        await host.Put(shop, MapTestHost.Listing());
        await Same(shop, "plc_a");
        await host.Act(shop, "hide", "Not theirs");
        Assert.Equal((HttpStatusCode.Conflict, """{"error":"not_on_map"}"""), (await host.Act(shop, "replace-place")) is var r ? (r.Status, r.Text) : default);
        await host.Act(shop, "restore");
        await Same(shop, "plc_a");
        await host.Act(shop, "reviewed");
        Assert.Null((await host.Row(shop)).ReplacesPlaceId);
        Assert.True(await OnMap("plc_a"));
        // And the merchant can take it back themselves.
        await Same(shop, "plc_a");
        await Same(shop, null);
        Assert.Null((await host.Row(shop)).ReplacesPlaceId);
    }

    [Fact]
    public async Task While_the_map_is_closed_merchants_learn_nothing_of_places()
    {
        await Add("plc_a", "Corner Cafe", "approved", Lat, Lon);
        await host.Send(HttpMethod.Put, "/v1/pay/operator/map/open", (await host.Operator()).Token, new { open = false });
        var shop = await host.Merchant();
        Assert.Equal(0, (await host.Put(shop, MapTestHost.Listing())).Body.GetProperty("samePlaces").GetArrayLength());
        Assert.Equal(HttpStatusCode.NotFound, (await Same(shop, "plc_a")).Status);
    }
}
