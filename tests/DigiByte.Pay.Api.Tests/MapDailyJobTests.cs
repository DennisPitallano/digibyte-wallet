using System.Net;
using DigiByte.Pay.Api.Data;
using DigiByte.Pay.Api.Services.Map;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace DigiByte.Pay.Api.Tests;

/// <summary>specs/048 T057: "Recently paid with DGB", listings that go quiet, and what is deleted (FR-028, FR-029, data-model).</summary>
public class MapDailyJobTests : IAsyncLifetime
{
    private readonly MapTestHost host = new();
    // Noon, so that "earlier today" exists. After the real time, so the API's own run at startup has nothing to do with it.
    private readonly TestClock clock = new(DateTime.UtcNow.Date.AddDays(1).AddHours(12));
    private MapAccount shop = null!;

    public async Task InitializeAsync() => shop = await host.Merchant();
    public async Task DisposeAsync() => await host.DisposeAsync();

    /// <summary>A new job each time, as after a restart: nothing is remembered between runs.</summary>
    private Task Run() => new MapDailyJob(host.Factory.Services.GetRequiredService<IServiceScopeFactory>(), NullLogger<MapDailyJob>.Instance, clock).RunAsync();

    private Task Publish(bool mark = true) => host.Put(shop, MapTestHost.Listing(change: l => l["showRecentlyPaid"] = mark));
    private async Task<bool> Marked() => (await host.Row(shop)).RecentlyPaid;
    private async Task<bool> Lapsed() => (await host.Row(shop)).LapsedAt is not null;

    private Task Change(Action<MapListing> change) => host.Factory.WithDb(async db =>
    {
        change(await db.MapListings.SingleAsync(l => l.StoreId == shop.StoreId));
        await db.SaveChangesAsync();
    });

    private async Task<string> Pay(DateTime at, string currency = "DGB", PaySessionStatus status = PaySessionStatus.Confirmed, bool simulated = false)
    {
        var id = $"ses_{Guid.NewGuid():N}"[..24];
        await host.Factory.WithDb(async db =>
        {
            db.Sessions.Add(new PaySession
            {
                Id = id, MerchantId = shop.Id, StoreId = shop.StoreId, AddressIndex = 0, Address = PayFactory.NewAddress(), AmountSatoshis = 100,
                Currency = currency, Status = status, Simulated = simulated, CreatedAt = at, ExpiresAt = at.AddHours(1), PaidAt = at,
            });
            await db.SaveChangesAsync();
        });
        return id;
    }

    // ----- The mark -----

    [Theory]
    [InlineData(PaySessionStatus.Paid)]
    [InlineData(PaySessionStatus.Confirmed)]
    public async Task A_dgb_payment_marks_a_store_that_asked_for_it(PaySessionStatus status)
    {
        await Publish();
        await Pay(clock.Now.AddDays(-3), status: status);
        await Run();
        Assert.True(await Marked());
    }

    [Theory]
    [InlineData("DD", PaySessionStatus.Confirmed, false, -3)]
    [InlineData("DGB", PaySessionStatus.Confirmed, true, -3)]
    [InlineData("DGB", PaySessionStatus.Refunded, false, -3)]
    [InlineData("DGB", PaySessionStatus.Underpaid, false, -3)]
    [InlineData("DGB", PaySessionStatus.Confirmed, false, -32)]
    public async Task Other_payments_do_not(string currency, PaySessionStatus status, bool simulated, int days)
    {
        await Publish();
        await Pay(clock.Now.AddDays(days), currency, status, simulated);
        await Run();
        Assert.False(await Marked());
    }

    [Fact]
    public async Task Without_the_switch_there_is_no_mark_and_turning_it_off_removes_it_at_once()
    {
        await Publish(mark: false);
        await Pay(clock.Now.AddDays(-3));
        await Run();
        Assert.False(await Marked());

        await Publish();
        await Run();
        Assert.True(await Marked());
        await Publish(mark: false);
        Assert.False(await Marked());
    }

    [Fact]
    public async Task Another_stores_payment_does_not_count()
    {
        await Publish();
        var other = await host.Merchant();
        await host.Put(other, MapTestHost.Listing(change: l => l["showRecentlyPaid"] = true));
        await Pay(clock.Now.AddDays(-3));
        await Run();
        Assert.Equal((true, false), (await Marked(), (await host.Row(other)).RecentlyPaid));
    }

    [Fact]
    public async Task The_mark_changes_only_from_one_day_to_the_next()
    {
        await Publish();
        await Run();
        await Pay(clock.Now.AddMinutes(-5));
        Assert.False(await Marked());
        // A restart runs it again on the same day. That must not show that a payment has just come in.
        await Run();
        Assert.False(await Marked());

        clock.Now = clock.Now.Date.AddDays(1).AddMinutes(5);
        await Run();
        Assert.True(await Marked());

        // Nor does it say when 30 days are over, to the minute.
        clock.Now = clock.Now.Date.AddDays(29).AddHours(23);
        await Run();
        Assert.True(await Marked());
        clock.Now = clock.Now.AddDays(2);
        await Run();
        Assert.False(await Marked());
    }

    // ----- Going quiet -----

    [Theory]
    [InlineData("published")]
    [InlineData("confirmed")]
    [InlineData("DGB")]
    [InlineData("DD")]
    public async Task A_listing_leaves_6_months_and_30_days_after_the_last_sign_of_life(string sign)
    {
        await Publish();
        var last = clock.Now;
        var old = last.AddYears(-2);
        await Change(l =>
        {
            l.PublishedAt = sign == "published" ? last : old;
            l.ConfirmedAt = sign switch { "published" => null, "confirmed" => last, _ => old };
        });
        if (sign is "DGB" or "DD") await Pay(last, sign);

        clock.Now = last.AddMonths(6).AddDays(29);
        await Run();
        Assert.False(await Lapsed());
        Assert.True(await host.IsPublic(shop));

        clock.Now = last.AddMonths(6).AddDays(31);
        await Run();
        Assert.True(await Lapsed());
        Assert.False(await host.IsPublic(shop));
        Assert.Equal("lapsed", (await host.Get(shop)).Body.GetProperty("state").GetString());
    }

    [Fact]
    public async Task Made_up_and_refunded_payments_do_not_keep_it()
    {
        await Publish();
        var old = clock.Now.AddMonths(-8);
        await Change(l => (l.PublishedAt, l.ConfirmedAt) = (old, old));
        await Pay(clock.Now.AddDays(-1), simulated: true);
        await Pay(clock.Now.AddDays(-1), status: PaySessionStatus.Refunded);
        await Run();
        Assert.True(await Lapsed());
    }

    [Fact]
    public async Task Only_the_merchant_brings_a_lapsed_listing_back()
    {
        await Publish();
        var old = clock.Now.AddMonths(-8);
        await Change(l => (l.PublishedAt, l.ConfirmedAt) = (old, old));
        // Its day passed while the API was down: the next run catches up.
        await Run();
        Assert.True(await Lapsed());

        await Pay(clock.Now.AddMinutes(-1));
        clock.Now = clock.Now.AddDays(1);
        await Run();
        Assert.True(await Lapsed());

        var (status, body, _) = await host.Send(HttpMethod.Post, MapTestHost.Url(shop, "/confirm"), shop.Token);
        Assert.Equal((HttpStatusCode.OK, "published"), (status, body.GetProperty("state").GetString()));
        await Run();
        Assert.True(await host.IsPublic(shop));
    }

    [Fact]
    public async Task A_draft_never_lapses()
    {
        await host.Put(shop, MapTestHost.Listing(publish: false));
        clock.Now = clock.Now.AddYears(3);
        await Run();
        Assert.False(await Lapsed());
    }

    [Fact]
    public async Task Someone_who_read_the_listing_before_the_run_cannot_save_over_it()
    {
        await Publish();
        await Pay(clock.Now.AddDays(-3));
        var before = (await host.Row(shop)).Version;
        await Run();
        Assert.Equal(HttpStatusCode.Conflict, (await host.Act(shop, "reviewed", version: before)).Status);
        // Nothing to change the second time.
        var after = (await host.Row(shop)).Version;
        await Run();
        Assert.Equal(after, (await host.Row(shop)).Version);
    }

    // ----- What is deleted -----

    [Fact]
    public async Task Resolved_reports_and_rejected_suggestions_go_after_12_months()
    {
        await Publish();
        var id = (await host.Row(shop)).Id;
        var (old, recent) = (clock.Now.AddMonths(-12).AddDays(-1), clock.Now.AddMonths(-12).AddDays(1));
        MapReport Report(string rid, DateTime? resolved, string? target = null) => new() { Id = rid, TargetId = target ?? id, Reason = "closed", CreatedAt = old, LastReportedAt = old, ResolvedAt = resolved };
        MapPlace Place(string pid, string status, DateTime? rejected) => new()
        {
            Id = pid, Name = "Shop", Category = "food", Country = "DE", Address = "Street 1", Town = "Berlin", TownLat = 52.5, TownLon = 13.4,
            AcceptsDgb = true, ProofUrl = "https://example.org/", Status = status, CreatedAt = old, RejectedAt = rejected,
        };
        await host.Factory.WithDb(async db =>
        {
            db.MapReports.AddRange(Report("rpt_old", old), Report("rpt_recent", recent), Report("rpt_open", null), Report("rpt_gone", null, "lst_deleted"), Report("rpt_place", null, "plc_removed"));
            db.MapPlaces.AddRange(Place("plc_old", MapPlaceStatus.Rejected, old), Place("plc_recent", MapPlaceStatus.Rejected, recent), Place("plc_removed", MapPlaceStatus.Removed, null));
            await db.SaveChangesAsync();
        });
        await Run();
        await host.Factory.WithDb(async db =>
        {
            Assert.Equal(["rpt_open", "rpt_place", "rpt_recent"], await db.MapReports.Select(r => r.Id).OrderBy(r => r).ToListAsync());
            Assert.Equal(["plc_recent", "plc_removed"], await db.MapPlaces.Select(p => p.Id).OrderBy(p => p).ToListAsync());
        });
    }

    // ----- When it runs -----

    [Theory]
    [InlineData("2026-12-27T00:00:00", 24 * 60 + 5)]
    [InlineData("2026-12-27T00:05:00", 24 * 60)]
    [InlineData("2026-12-27T23:59:00", 6)]
    public void It_runs_once_a_day_shortly_after_midnight_utc(string now, int minutes) =>
        Assert.Equal(TimeSpan.FromMinutes(minutes), MapDailyJob.UntilNextDay(new DateTimeOffset(DateTime.Parse(now), TimeSpan.Zero)));

    [Fact]
    public void It_is_one_of_the_apis_own_jobs() =>
        Assert.Single(host.Factory.Services.GetServices<Microsoft.Extensions.Hosting.IHostedService>().OfType<MapDailyJob>());

    [Fact]
    public async Task It_runs_when_the_api_starts()
    {
        await Publish();
        await Pay(clock.Now.AddDays(-3));
        using var job = new MapDailyJob(host.Factory.Services.GetRequiredService<IServiceScopeFactory>(), NullLogger<MapDailyJob>.Instance, clock);
        await job.StartAsync(default);
        for (var i = 0; i < 100 && !await Marked(); i++) await Task.Delay(50);
        await job.StopAsync(default);
        Assert.True(await Marked());
    }
}
