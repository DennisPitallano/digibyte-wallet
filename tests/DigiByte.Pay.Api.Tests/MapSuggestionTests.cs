using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using DigiByte.Pay.Api.Data;
using DigiByte.Pay.Api.Services.Map;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace DigiByte.Pay.Api.Tests;

/// <summary>specs/048 T065: visitors suggesting a business without a DigiPay store (FR-024, FR-030, FR-031).</summary>
public class MapSuggestionTests : IAsyncLifetime
{
    private const string Suggestions = "/v1/pay/public/map/suggestions";
    private const string Invalid = "invalid_field";
    private readonly MapTestHost host = new();
    private object berlin = null!;
    private int visitor;

    public async Task InitializeAsync()
    {
        await Open(true);
        var town = (await host.Send(HttpMethod.Get, "/v1/pay/public/map/places?q=Berlin", null)).Body.EnumerateArray().First(t => t.GetProperty("cc").GetString() == "DE");
        berlin = new { name = "Berlin", cc = "DE", lat = town.GetProperty("lat").GetDouble(), lon = town.GetProperty("lon").GetDouble() };
    }

    public async Task DisposeAsync() => await host.DisposeAsync();

    private async Task Open(bool open) => await host.Send(HttpMethod.Put, "/v1/pay/operator/map/open", (await host.Operator()).Token, new { open });

    private Dictionary<string, object?> Body(params (string Field, object? Value)[] changes)
    {
        var body = new Dictionary<string, object?>
        {
            ["name"] = "Blue Note Records", ["category"] = "shopping", ["address"] = "Example Street 5", ["town"] = berlin, ["dgb"] = true, ["dd"] = false,
            ["proofUrl"] = "https://example.org/we-take-dgb",
        };
        foreach (var (field, value) in changes) body[field] = value;
        return body;
    }

    private async Task<(HttpStatusCode Status, string Text, TimeSpan? RetryAfter)> Suggest(object? body, string? from = null, string? token = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, Suggestions) { Content = JsonContent.Create(body) };
        request.Headers.TryAddWithoutValidation("X-Forwarded-For", from ?? $"198.51.{Interlocked.Increment(ref visitor) / 250}.{visitor % 250 + 1}");
        if (token is not null) request.Headers.Authorization = new("Bearer", token);
        using var response = await host.Client.SendAsync(request);
        return (response.StatusCode, await response.Content.ReadAsStringAsync(), response.Headers.RetryAfter?.Delta);
    }

    private async Task<List<MapPlace>> Stored()
    {
        List<MapPlace> all = [];
        await host.Factory.WithDb(async db => all = await db.MapPlaces.AsNoTracking().ToListAsync());
        return all;
    }

    private Task Add(string id, string name, string status, double lat = 52.52, double lon = 13.41) => host.Factory.WithDb(async db =>
    {
        db.MapPlaces.Add(new MapPlace
        {
            Id = id, Name = name, Category = "food", Country = "DE", Address = "Street 1, Berlin", Town = "Berlin", TownLat = 52.52437, TownLon = 13.41053, Lat = lat, Lon = lon,
            AcceptsDgb = true, ProofUrl = "https://example.org/secret-proof", Status = status, CheckedAt = DateTime.UtcNow,
        });
        await db.SaveChangesAsync();
    });

    [Fact]
    public async Task A_suggestion_waits_and_holds_nothing_about_the_visitor()
    {
        var (status, text, _) = await Suggest(Body(("name", "  Blue   Note Records "), ("website", "https://example.org")), "198.51.100.77");
        Assert.Equal((HttpStatusCode.Created, ""), (status, text));
        var row = Assert.Single(await Stored());
        Assert.Equal(("Blue Note Records", "shopping", "Example Street 5, Berlin", "DE", "waiting"), (row.Name, row.Category, row.Address, row.Country, row.Status));
        Assert.StartsWith("Berlin", row.Town);
        Assert.Equal((true, false, null, null), (row.AcceptsDgb, row.AcceptsDd, row.Lat, row.CheckedAt));
        Assert.DoesNotContain("198.51.100.77", JsonSerializer.Serialize(row));
        // The whole table: a new field must be thought about here.
        Assert.Equal(["AcceptsDd", "AcceptsDgb", "Address", "Category", "CheckedAt", "Country", "CreatedAt", "Id", "Lat", "Lon", "Name", "ProofUrl", "RejectedAt", "Status",
            "Town", "TownLat", "TownLon", "Version", "Website"], typeof(MapPlace).GetProperties().Select(p => p.Name).Order(StringComparer.Ordinal));

        Assert.Equal(HttpStatusCode.NotFound, (await host.Send(HttpMethod.Get, $"/v1/pay/public/map/listings/{row.Id}", null)).Status);
        Assert.DoesNotContain("Blue Note", (await host.Send(HttpMethod.Get, "/v1/pay/public/map/listings", (await host.Operator()).Token)).Text);
    }

    [Fact]
    public async Task What_is_wrong_is_said_and_does_not_count()
    {
        const string me = "198.51.100.5";
        async Task Refused(string error, string field, object? body)
        {
            var (status, text, _) = await Suggest(body, me);
            Assert.Equal((HttpStatusCode.BadRequest, $$"""{"error":"{{error}}","field":"{{field}}"}"""), (status, text));
        }
        await Refused(Invalid, "name", null);
        await Refused(Invalid, "name", Body(("name", "x")));
        await Refused(Invalid, "name", Body(("name", new string('x', 61))));
        await Refused(Invalid, "category", Body(("category", "bank")));
        await Refused(Invalid, "address", Body(("address", " ")));
        await Refused(Invalid, "address", Body(("address", new string('x', 201))));
        await Refused(Invalid, "currency", Body(("dgb", false)));
        await Refused(Invalid, "website", Body(("website", "http://example.org")));
        await Refused("proof_required", "proofUrl", Body(("proofUrl", null)));
        await Refused("proof_required", "proofUrl", Body(("proofUrl", " ")));
        foreach (var bad in new[] { "http://example.org/x", "javascript:alert(1)", "https://user:pw@example.org/", "https://127.0.0.1/", "https://localhost/", "https://example.org/" + new string('x', 500) })
            await Refused(Invalid, "proofUrl", Body(("proofUrl", bad)));
        // Only a town of our own list, exactly as it was given.
        await Refused(Invalid, "town", Body(("town", null)));
        await Refused(Invalid, "town", Body(("town", new { name = "Berlin", cc = "DE", lat = 10.0, lon = 10.0 })));
        await Refused(Invalid, "town", Body(("town", new { name = "Atlantis", cc = "DE", lat = 52.52437, lon = 13.41053 })));
        Assert.Empty(await Stored());

        Assert.Equal(HttpStatusCode.Created, (await Suggest(Body(("proofUrl", "https://example.org/" + new string('x', 480))), me)).Status);
        Assert.Equal(HttpStatusCode.Created, (await Suggest(Body(("name", "Other"), ("dgb", false), ("dd", true)), me)).Status);
    }

    [Fact]
    public async Task A_pin_waits_for_the_operator_and_must_be_near_the_town()
    {
        foreach (var bad in new object[] { new { }, new { lat = 52.5 }, new { lat = 95.0, lon = 13.4 }, new { lat = 52.5, lon = 200.0 }, new { lat = 48.85, lon = 2.35 } })
        {
            var (status, text, _) = await Suggest(Body(("pin", bad)));
            Assert.Equal((HttpStatusCode.BadRequest, "{\"error\":\"invalid_field\",\"field\":\"pin\"}"), (status, text));
        }
        Assert.Empty(await Stored());

        Assert.Equal(HttpStatusCode.Created, (await Suggest(Body(("pin", new { lat = 52.531, lon = 13.402 })))).Status);
        var row = Assert.Single(await Stored());
        Assert.Equal((52.531, 13.402, "waiting"), (row.Lat, row.Lon, row.Status));
        var token = (await host.Operator()).Token;
        Assert.DoesNotContain("52.531", (await host.Send(HttpMethod.Get, "/v1/pay/public/map/listings", token)).Text);
        Assert.Equal(HttpStatusCode.NotFound, (await host.Send(HttpMethod.Get, $"/v1/pay/public/map/listings/{row.Id}", token)).Status);
        Assert.Equal(52.531, (await host.Send(HttpMethod.Get, "/v1/pay/operator/map", token)).Body.GetProperty("suggestions")[0].GetProperty("lat").GetDouble());
    }

    [Fact]
    public async Task A_visitor_gets_five_an_hour()
    {
        const string me = "2001:db8:1:2::1";
        for (var i = 0; i < 5; i++) Assert.Equal(HttpStatusCode.Created, (await Suggest(Body(), me)).Status);
        var (status, text, retry) = await Suggest(Body(), "2001:db8:1:2::9");
        Assert.Equal((HttpStatusCode.TooManyRequests, """{"error":"too_many_requests"}"""), (status, text));
        Assert.InRange(retry!.Value, TimeSpan.FromMinutes(59), TimeSpan.FromMinutes(60));
        Assert.Equal(HttpStatusCode.Created, (await Suggest(Body())).Status);
    }

    [Fact]
    public async Task At_most_200_wait_also_when_many_arrive_at_once()
    {
        await host.Factory.WithDb(async db =>
        {
            for (var i = 0; i < MapSuggestionIntake.MaxWaiting - 3; i++)
                db.MapPlaces.Add(new MapPlace { Id = $"plc_{i}", Name = "Shop", Category = "food", Country = "DE", Address = "x", Town = "Berlin", ProofUrl = "https://example.org/" });
            await db.SaveChangesAsync();
        });
        var answers = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Suggest(Body())));
        Assert.Equal(3, answers.Count(a => a.Status == HttpStatusCode.Created));
        Assert.All(answers.Where(a => a.Status != HttpStatusCode.Created), a => Assert.Equal((HttpStatusCode.ServiceUnavailable, """{"error":"queue_full"}"""), (a.Status, a.Text)));
        Assert.Equal(MapSuggestionIntake.MaxWaiting, (await Stored()).Count);
    }

    [Fact]
    public async Task A_closed_map_takes_them_too_but_never_says_what_is_listed()
    {
        var shop = await host.Merchant();
        await host.Put(shop, MapTestHost.Listing());
        await Open(false);
        // "Corner Cafe" is listed in that town. The answer is the same as for a place nobody has listed.
        foreach (var name in new[] { "Corner Cafe", "Blue Note Records" })
            foreach (var token in new[] { null, shop.Token, "dps_wrong_token" })
                Assert.Equal((HttpStatusCode.Created, ""), (await Suggest(Body(("name", name)), token: token)) is var a ? (a.Status, a.Text) : default);
        Assert.All(await Stored(), p => Assert.Equal(MapPlaceStatus.Waiting, p.Status));

        var op = (await host.Operator()).Token;
        Assert.Equal(HttpStatusCode.Conflict, (await Suggest(Body(("name", "Corner Cafe")), token: op)).Status);
        // The same rules and limits as on the open map.
        Assert.Equal((HttpStatusCode.BadRequest, """{"error":"proof_required","field":"proofUrl"}"""), (await Suggest(Body(("proofUrl", null)))) is var b ? (b.Status, b.Text) : default);
        for (var i = 0; i < MapSuggestionIntake.PerVisitor; i++) Assert.Equal(HttpStatusCode.Created, (await Suggest(Body(), "203.0.113.77")).Status);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await Suggest(Body(), "203.0.113.77")).Status);
    }

    // ----- "Is it this one?" -----

    [Fact]
    public async Task A_similar_public_place_in_that_town_is_asked_about()
    {
        var shop = await host.Merchant();
        await host.Put(shop, MapTestHost.Listing());
        var id = (await host.Row(shop)).Id;

        var (status, text, _) = await Suggest(Body(("name", "CORNER-CAFÉ Berlin")));
        Assert.Equal(HttpStatusCode.Conflict, status);
        var answer = JsonDocument.Parse(text).RootElement;
        Assert.Equal("maybe_same", answer.GetProperty("error").GetString());
        var match = answer.GetProperty("match");
        Assert.Equal((id, "store", "Corner Cafe", "Teststrasse 12, Berlin"), (match.GetProperty("id").GetString(), match.GetProperty("kind").GetString(), match.GetProperty("name").GetString(), match.GetProperty("address").GetString()));
        Assert.Equal(["address", "cat", "cc", "id", "kind", "name"], match.EnumerateObject().Select(p => p.Name).Order());
        Assert.Empty(await Stored());

        Assert.Equal(HttpStatusCode.Created, (await Suggest(Body(("name", "Corner Cafe"), ("sameAsChecked", true)))).Status);
        Assert.Equal(HttpStatusCode.Created, (await Suggest(Body(("name", "Another Shop")))).Status);
    }

    [Fact]
    public async Task Nothing_that_is_not_public_shows_through_the_question()
    {
        var hidden = await host.Merchant();
        await host.Put(hidden, MapTestHost.Listing(change: b => b["name"] = "Hidden Shop"));
        await host.Act(hidden, "hide", "Fake");
        var draft = await host.Merchant();
        await host.Put(draft, MapTestHost.Listing(publish: false, change: b => b["name"] = "Draft Shop"));
        foreach (var status in new[] { "waiting", "rejected", "removed", "replaced" }) await Add($"plc_{status}", $"{status} Shop", status);
        foreach (var name in new[] { "Hidden Shop", "Draft Shop", "Waiting Shop", "Rejected Shop", "Removed Shop", "Replaced Shop" })
            Assert.Equal(HttpStatusCode.Created, (await Suggest(Body(("name", name)))).Status);

        // An area is compared and answered with what everyone sees of it.
        var home = await host.Merchant();
        await host.Put(home, MapTestHost.Listing(change: b => { b["name"] = "Home Bakery"; b["approximate"] = true; b["address"] = "Private Lane 7"; }));
        var (asked, text, _) = await Suggest(Body(("name", "Home Bakery")));
        Assert.Equal(HttpStatusCode.Conflict, asked);
        Assert.DoesNotContain("Private Lane", text);
        Assert.Contains("Near ", text);
        await Add("plc_ok", "Approved Shop", "approved");
        var (_, place, _) = await Suggest(Body(("name", "Approved Shop")));
        Assert.Contains("plc_ok", place);
        Assert.DoesNotContain("secret-proof", place);
    }

    [Theory]
    [InlineData("Corner Cafe", "corner café", true)]
    [InlineData("Corner Cafe", "Cornercafe", true)]
    [InlineData("Corner Cafe", "The Corner Cafe", true)]
    [InlineData("Joe's Pizza", "Joes Pizza", true)]
    [InlineData("Corner Cafe", "Cornar Cafe", true)]
    [InlineData("Müller & Söhne", "Muller Sohne", true)]
    [InlineData("寿司 さくら", "寿司さくら", true)]
    [InlineData("Corner Cafe", "Corner Books", false)]
    [InlineData("Bar", "Bar Berlin", false)]
    [InlineData("Bar", "Car", false)]
    [InlineData("Rosa", "Rose", false)]
    [InlineData("!!!", "???", false)]
    public void Names_are_compared_loosely(string a, string b, bool same)
    {
        Assert.Equal(same, PlaceMatcher.SimilarNames(a, b));
        Assert.Equal(same, PlaceMatcher.SimilarNames(b, a));
    }

    [Fact]
    public async Task Only_within_15_km_and_across_the_date_line()
    {
        // 14 and 16 km north of the centre.
        await Add("plc_near", "Near Shop", "approved", 52.52437 + 14 / 111.2);
        await Add("plc_far", "Far Away Books", "approved", 52.52437 + 16 / 111.2);
        Assert.Equal(HttpStatusCode.Conflict, (await Suggest(Body(("name", "Near Shop")))).Status);
        Assert.Equal(HttpStatusCode.Created, (await Suggest(Body(("name", "Far Away Books")))).Status);
        Assert.InRange(PlaceMatcher.Km(-17, 179.99, -17, -179.99), 2, 2.3);
    }

    [Fact]
    public async Task Nothing_typed_is_logged_and_the_links_are_never_opened()
    {
        var log = new LogLines();
        host.Factory.Services.GetRequiredService<ILoggerFactory>().AddProvider(log);
        await Suggest(Body(("name", "Zanzibar"), ("proofUrl", "https://zanzibar.example/post")), "198.51.100.77");
        await Suggest(Body(("name", "Zanzibar"), ("proofUrl", "bad")), "198.51.100.77");
        Assert.NotEmpty(log.Written);
        // A request to it would be logged by the HTTP client too.
        Assert.DoesNotContain(log.Written, l => l.Contains("zanzibar", StringComparison.OrdinalIgnoreCase) || l.Contains("198.51.100.77"));
    }
}
