using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using DigiByte.Pay.Api.Data;
using DigiByte.Pay.Api.Services.Map;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace DigiByte.Pay.Api.Tests;

/// <summary>specs/048 T058: visitors' reports, from sending one to an operator closing it (FR-025, FR-026, FR-036).</summary>
public class MapReportTests : IAsyncLifetime
{
    private const string Reports = "/v1/pay/public/map/reports";
    private readonly MapTestHost host = new();
    private MapAccount shop = null!;
    private string id = "";
    private int visitor;

    public async Task InitializeAsync()
    {
        shop = await host.Merchant();
        await host.Put(shop, MapTestHost.Listing());
        id = (await host.Row(shop)).Id;
        await Open(true);
    }

    public async Task DisposeAsync() => await host.DisposeAsync();

    private async Task Open(bool open) => await host.Send(HttpMethod.Put, "/v1/pay/operator/map/open", (await host.Operator()).Token, new { open });

    /// <summary>Sends a report, as a new visitor unless an address is given.</summary>
    private async Task<(HttpStatusCode Status, string Text, TimeSpan? RetryAfter)> Report(object? body, string? from = null, string? token = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, Reports) { Content = JsonContent.Create(body) };
        request.Headers.TryAddWithoutValidation("X-Forwarded-For", from ?? $"198.51.{Interlocked.Increment(ref visitor) / 250}.{visitor % 250 + 1}");
        if (token is not null) request.Headers.Authorization = new("Bearer", token);
        using var response = await host.Client.SendAsync(request);
        return (response.StatusCode, await response.Content.ReadAsStringAsync(), response.Headers.RetryAfter?.Delta);
    }

    private Task<(HttpStatusCode Status, string Text, TimeSpan? RetryAfter)> Report(string reason = "closed", string? note = null, string? from = null) =>
        Report(new { targetId = id, reason, note }, from);

    private async Task<List<MapReport>> Stored()
    {
        List<MapReport> all = [];
        await host.Factory.WithDb(async db => all = await db.MapReports.AsNoTracking().OrderBy(r => r.CreatedAt).ToListAsync());
        return all;
    }

    private async Task<(HttpStatusCode Status, JsonElement Body, string Text)> Resolve(string report, object body, string? token = null) =>
        await host.Send(HttpMethod.Post, $"/v1/pay/operator/map/reports/{report}/resolve", token ?? (await host.Operator()).Token, body);

    // ----- Sending -----

    [Theory]
    [InlineData("closed")]
    [InlineData("no_dgb")]
    [InlineData("wrong_place")]
    [InlineData("abusive")]
    [InlineData("owner_removal")]
    public async Task Each_reason_is_stored_with_nothing_about_the_visitor(string reason)
    {
        var (status, text, _) = await Report(reason, " It   moved ", "198.51.100.77");
        Assert.Equal((HttpStatusCode.Created, ""), (status, text));
        var row = Assert.Single(await Stored());
        Assert.Equal((id, reason, 1, """["It moved"]"""), (row.TargetId, row.Reason, row.Count, row.Notes));
        Assert.DoesNotContain("198.51.100.77", JsonSerializer.Serialize(row));
        // The whole table: a new field must be thought about here.
        Assert.Equal(["Count", "CreatedAt", "Id", "LastReportedAt", "Notes", "Reason", "ResolvedAt", "TargetId"], typeof(MapReport).GetProperties().Select(p => p.Name).Order());
    }

    [Fact]
    public async Task What_is_wrong_with_a_report_is_said()
    {
        string At(string field) => $$"""{"error":"invalid_field","field":"{{field}}"}""";
        foreach (var (body, field) in new (object?, string)[]
                 {
                     (null, "targetId"), (new { }, "targetId"), (new { targetId = new string('x', 33), reason = "closed" }, "targetId"), (new { targetId = id }, "reason"),
                     (new { targetId = id, reason = "Closed" }, "reason"), (new { targetId = id, reason = "boring" }, "reason"), (new { targetId = 5 }, "targetId"),
                     (new { targetId = id, reason = "closed", note = new string('x', 281) }, "note"),
                 })
        {
            var (status, text, _) = await Report(body);
            Assert.Equal((HttpStatusCode.BadRequest, At(field)), (status, text));
        }
        Assert.Empty(await Stored());
        Assert.Equal(HttpStatusCode.Created, (await Report(note: new string('ü', 280))).Status);
        Assert.Equal(HttpStatusCode.Created, (await Report("no_dgb", "   ")).Status);
        Assert.Null((await Stored())[1].Notes);
    }

    [Fact]
    public async Task Only_what_is_public_can_be_reported()
    {
        async Task Refused(string target)
        {
            var (status, text, _) = await Report(new { targetId = target, reason = "closed" });
            Assert.Equal((HttpStatusCode.NotFound, """{"error":"not_found"}"""), (status, text));
        }
        await Refused("lst_unknown");
        await Refused(shop.StoreId);

        var draft = await host.Merchant();
        await host.Put(draft, MapTestHost.Listing(publish: false));
        await Refused((await host.Row(draft)).Id);

        await host.Act(shop, "hide", "Not a shop");
        await Refused(id);
        await host.Act(shop, "restore");
        Assert.Equal(HttpStatusCode.Created, (await Report()).Status);

        await Open(false);
        Assert.Equal((HttpStatusCode.NotFound, """{"error":"map_closed"}"""), (await Report()) is var closed ? (closed.Status, closed.Text) : default);
        Assert.Equal(HttpStatusCode.Created, (await Report(new { targetId = id, reason = "closed" }, token: (await host.Operator()).Token)).Status);
    }

    [Fact]
    public async Task An_approved_place_can_be_reported_too()
    {
        MapPlace Place(string pid, string status) => new()
        {
            Id = pid, Name = "Shop", Category = "food", Country = "DE", Address = "Street 1", Town = "Berlin", TownLat = 52.5, TownLon = 13.4, Lat = 52.5, Lon = 13.4,
            AcceptsDgb = true, ProofUrl = "https://example.org/", Status = status, CheckedAt = DateTime.UtcNow,
        };
        await host.Factory.WithDb(async db =>
        {
            db.MapPlaces.AddRange(Place("plc_approved", MapPlaceStatus.Approved), Place("plc_waiting", MapPlaceStatus.Waiting));
            await db.SaveChangesAsync();
        });
        Assert.Equal(HttpStatusCode.Created, (await Report(new { targetId = "plc_approved", reason = "closed" })).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await Report(new { targetId = "plc_waiting", reason = "closed" })).Status);
    }

    [Fact]
    public async Task A_visitor_gets_five_an_hour_and_refused_ones_do_not_count()
    {
        const string me = "198.51.100.5";
        for (var i = 0; i < 6; i++) Assert.Equal(HttpStatusCode.BadRequest, (await Report("boring", from: me)).Status);
        for (var i = 0; i < 6; i++) Assert.Equal(HttpStatusCode.NotFound, (await Report(new { targetId = "lst_unknown", reason = "closed" }, me)).Status);
        for (var i = 0; i < 5; i++) Assert.Equal(HttpStatusCode.Created, (await Report(from: me)).Status);
        var (status, text, retry) = await Report("abusive", from: me);
        Assert.Equal((HttpStatusCode.TooManyRequests, """{"error":"too_many_requests"}"""), (status, text));
        Assert.InRange(retry!.Value, TimeSpan.FromMinutes(59), TimeSpan.FromMinutes(60));
        Assert.Equal(HttpStatusCode.Created, (await Report()).Status);
    }

    [Theory]
    [InlineData("2001:db8:1:2::{0}", "2001:db8:1:3::1")]
    [InlineData("visitor:2001:db8:1:2:{0}::", "visitor:2001:db8:1:3::1")]
    public async Task One_ipv6_connection_is_one_visitor(string addresses, string other)
    {
        var intake = new MapReportIntake(host.Factory.Services.GetRequiredService<IServiceScopeFactory>());
        async Task<MapReportResult> Add(string from) => (await intake.AddAsync(from, id, "closed", null, default)).Result;
        for (var i = 1; i <= 5; i++) Assert.Equal(MapReportResult.Stored, await Add(string.Format(addresses, i)));
        Assert.Equal(MapReportResult.TooMany, await Add(string.Format(addresses, 6)));
        Assert.Equal(MapReportResult.Stored, await Add(other));
    }

    [Fact]
    public async Task The_hour_counts_from_each_report()
    {
        var clock = new TestClock(new DateTime(2026, 12, 27, 12, 0, 0, DateTimeKind.Utc));
        var intake = new MapReportIntake(host.Factory.Services.GetRequiredService<IServiceScopeFactory>(), clock);
        async Task<MapReportResult> Add() => (await intake.AddAsync("me", id, "closed", null, default)).Result;
        for (var i = 0; i < 5; i++)
        {
            Assert.Equal(MapReportResult.Stored, await Add());
            clock.Now = clock.Now.AddMinutes(10);
        }
        Assert.Equal(MapReportResult.TooMany, await Add());
        clock.Now = clock.Now.AddMinutes(10);
        Assert.Equal(MapReportResult.Stored, await Add());
        Assert.Equal(MapReportResult.TooMany, await Add());
    }

    // ----- Merging and the cap -----

    [Fact]
    public async Task Reports_for_the_same_place_and_reason_are_one_with_a_count()
    {
        for (var i = 1; i <= 8; i++) await Report(note: $"note {i}");
        await Report();
        await Report("abusive");
        var all = await Stored();
        Assert.Equal([("closed", 9), ("abusive", 1)], all.Select(r => (r.Reason, r.Count)));
        // The first two and the latest three.
        Assert.Equal("""["note 1","note 2","note 6","note 7","note 8"]""", all[0].Notes);
        Assert.True(all[0].LastReportedAt > all[0].CreatedAt);
    }

    [Fact]
    public async Task Five_long_notes_in_any_script_fit()
    {
        for (var i = 0; i < 6; i++) Assert.Equal(HttpStatusCode.Created, (await Report(note: string.Concat(Enumerable.Repeat("😀", 140)))).Status);
        Assert.InRange((await Stored())[0].Notes!.Length, 8000, 9000);
    }

    [Fact]
    public async Task Reports_that_arrive_together_are_merged_too()
    {
        var answers = await Task.WhenAll(Enumerable.Range(0, 12).Select(_ => Report()));
        Assert.All(answers, a => Assert.Equal(HttpStatusCode.Created, a.Status));
        Assert.Equal(12, Assert.Single(await Stored()).Count);
    }

    [Fact]
    public async Task Two_running_copies_of_the_api_still_merge()
    {
        var scopes = host.Factory.Services.GetRequiredService<IServiceScopeFactory>();
        var results = await Task.WhenAll(new[] { new MapReportIntake(scopes), new MapReportIntake(scopes) }.Select(i => i.AddAsync("me", id, "closed", null, default)));
        Assert.All(results, r => Assert.Equal(MapReportResult.Stored, r.Result));
        Assert.Equal(2, Assert.Single(await Stored()).Count);
    }

    [Fact]
    public async Task With_500_open_only_repeats_are_taken()
    {
        await Report();
        await host.Factory.WithDb(async db =>
        {
            for (var i = 1; i < MapReportIntake.MaxOpen; i++) db.MapReports.Add(new MapReport { Id = $"rpt_{i}", TargetId = $"lst_{i}", Reason = "closed" });
            await db.SaveChangesAsync();
        });
        var (status, text, _) = await Report("abusive");
        Assert.Equal((HttpStatusCode.ServiceUnavailable, """{"error":"queue_full"}"""), (status, text));
        Assert.Equal(HttpStatusCode.Created, (await Report()).Status);
        await host.Factory.WithDb(db => db.MapReports.Where(r => r.Id == "rpt_1").ExecuteDeleteAsync());
        Assert.Equal(HttpStatusCode.Created, (await Report("abusive")).Status);
    }

    // ----- What operators do with them -----

    [Fact]
    public async Task Operators_see_reports_and_nothing_is_hidden_by_them()
    {
        for (var i = 0; i < 20; i++) await Report("abusive", i == 0 ? "<b>Fake</b>" : null);
        Assert.True(await host.IsPublic(shop));
        var queue = await host.Queue();
        Assert.Equal(1, queue.GetProperty("counts").GetProperty("reports").GetInt32());
        var report = Assert.Single(queue.GetProperty("reports").EnumerateArray());
        Assert.Equal(("abusive", 20, "<b>Fake</b>"), (report.GetProperty("reason").GetString(), report.GetProperty("count").GetInt32(), report.GetProperty("notes")[0].GetString()));
        var listing = report.GetProperty("listing");
        Assert.Equal((id, true), (listing.GetProperty("id").GetString(), listing.GetProperty("onMap").GetBoolean()));

        // The version in it is the one to act with.
        var hide = await host.Send(HttpMethod.Post, $"/v1/pay/operator/map/listings/{id}/hide", (await host.Operator()).Token,
            new { version = listing.GetProperty("version").GetString(), reason = "Fake" });
        Assert.Equal(HttpStatusCode.OK, hide.Status);
        Assert.False((await host.Queue()).GetProperty("reports")[0].GetProperty("listing").GetProperty("onMap").GetBoolean());
    }

    [Fact]
    public async Task A_resolved_report_is_recorded_and_the_next_one_is_new()
    {
        await Report();
        var first = Assert.Single(await Stored());
        await Report(note: "Please read this");
        Assert.Equal(HttpStatusCode.BadRequest, (await Resolve(first.Id, new { })).Status);
        // Someone added to it since the operator looked.
        Assert.Equal((HttpStatusCode.Conflict, """{"error":"changed"}"""), (await Resolve(first.Id, new { count = 1 })) is var old ? (old.Status, old.Text) : default);
        Assert.Equal(HttpStatusCode.NoContent, (await Resolve(first.Id, new { count = 2 })).Status);
        Assert.Equal(HttpStatusCode.NotFound, (await Resolve(first.Id, new { count = 2 })).Status);
        Assert.Equal(0, (await host.Queue()).GetProperty("counts").GetProperty("reports").GetInt32());

        await Report();
        Assert.Equal([2, 1], (await Stored()).Select(r => r.Count));
        var op = await host.Operator();
        await host.Factory.WithDb(async db =>
        {
            var action = await db.MapOperatorActions.SingleAsync(a => a.Action == "resolve_report");
            Assert.Equal((op.Id, id, shop.Id, "closed"), (action.OperatorMerchantId, action.TargetId, action.TargetMerchantId, action.Reason));
        });
    }

    [Fact]
    public async Task Nobody_else_can_resolve_or_learn_that_reports_exist()
    {
        await Report();
        var report = (await Stored())[0].Id;
        foreach (var token in new[] { shop.Token, shop.ApiKey, (await host.Operator()).ApiKey, "dps_wrong_token" })
            foreach (var body in new object[] { new { count = 1 }, "x" })
                Assert.Equal((HttpStatusCode.NotFound, ""), (await Resolve(report, body, token)) is var a ? (a.Status, a.Text) : default);
        Assert.Null((await Stored())[0].ResolvedAt);
        Assert.DoesNotContain("report", (await host.Get(shop)).Text, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Reports_go_with_the_store()
    {
        await Report();
        await host.Factory.WithDb(async db =>
        {
            db.Stores.Add(new PayStore { Id = "sto_second_one", MerchantId = shop.Id, Name = "Second", Network = "mainnet" });
            await db.SaveChangesAsync();
        });
        Assert.Equal(HttpStatusCode.OK, (await host.Send(HttpMethod.Delete, $"/v1/pay/stores/{shop.StoreId}", shop.Token)).Status);
        Assert.Empty(await Stored());
    }

    [Fact]
    public async Task Neither_the_visitor_nor_the_note_is_logged()
    {
        var log = new LogLines();
        host.Factory.Services.GetRequiredService<ILoggerFactory>().AddProvider(log);
        await Report(note: "Zanzibar", from: "198.51.100.77");
        await Report(note: "Zanzibar", from: "198.51.100.77");
        Assert.NotEmpty(log.Written);
        Assert.DoesNotContain(log.Written, l => l.Contains("Zanzibar") || l.Contains("198.51.100.77"));
    }
}
