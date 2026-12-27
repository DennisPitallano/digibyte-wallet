using DigiByte.Pay.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace DigiByte.Pay.Api.Services.Map;

/// <summary>
/// The merchant map's one short run a day (specs/048 research R8, R9): refreshes "Recently paid with DGB", takes listings off that
/// have been quiet too long, and deletes old reports and rejected suggestions. Also runs at startup, which makes up for a missed day.
/// </summary>
public sealed class MapDailyJob(IServiceScopeFactory scopes, ILogger<MapDailyJob> log, TimeProvider? clock = null) : BackgroundService
{
    private static readonly TimeSpan RetryAfter = TimeSpan.FromHours(1);
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            var wait = RetryAfter;
            try
            {
                await RunAsync(stoppingToken);
                wait = UntilNextDay(_clock.GetUtcNow());
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested) { log.LogWarning(ex, "The merchant map's daily run failed; trying again in an hour"); }
            await Task.Delay(wait, _clock, stoppingToken);
        }
    }

    /// <summary>To a few minutes after the next midnight, UTC.</summary>
    public static TimeSpan UntilNextDay(DateTimeOffset now) => now.UtcDateTime.Date.AddDays(1).AddMinutes(5) - now.UtcDateTime;

    public async Task RunAsync(CancellationToken ct = default)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<DigiPayDbContext>();
        var now = _clock.GetUtcNow().UtcDateTime;
        await MarkAsync(db, now, ct);
        var lapsed = await LapseAsync(db, now, ct);
        await DeleteOldAsync(db, now, ct);
        if (lapsed > 0) log.LogInformation("{Count} quiet listings left the merchant map", lapsed);
    }

    /// <summary>
    /// Counts only payments made before today (UTC), so a second run on the same day, after a restart, changes nothing and the mark
    /// never tells when a payment arrived (FR-028).
    /// </summary>
    private static async Task MarkAsync(DigiPayDbContext db, DateTime now, CancellationToken ct)
    {
        var until = now.Date;
        var since = until.AddDays(-30);
        var paid = Completed(db).Where(s => s.Currency == "DGB" && s.PaidAt >= since && s.PaidAt < until);
        // A new version, so a merchant or operator who read the listing before can't save over this.
        var version = Guid.NewGuid();
        await db.MapListings.Where(l => l.RecentlyPaid && !(l.ShowRecentlyPaid && paid.Any(s => s.StoreId == l.StoreId)))
            .ExecuteUpdateAsync(u => u.SetProperty(l => l.RecentlyPaid, false).SetProperty(l => l.Version, version), ct);
        await db.MapListings.Where(l => !l.RecentlyPaid && l.ShowRecentlyPaid && paid.Any(s => s.StoreId == l.StoreId))
            .ExecuteUpdateAsync(u => u.SetProperty(l => l.RecentlyPaid, true).SetProperty(l => l.Version, version), ct);
    }

    /// <summary>Stored, not worked out when read, so a later payment doesn't bring a listing back: only its merchant does.</summary>
    private static Task<int> LapseAsync(DigiPayDbContext db, DateTime now, CancellationToken ct)
    {
        var since = MapVisibility.QuietSince(now);
        var version = Guid.NewGuid();
        var paid = Completed(db).Where(s => s.PaidAt >= since);
        return db.MapListings.Where(l => l.LapsedAt == null && l.PublishedAt < since && (l.ConfirmedAt == null || l.ConfirmedAt < since)
                && !paid.Any(s => s.StoreId == l.StoreId))
            .ExecuteUpdateAsync(u => u.SetProperty(l => l.LapsedAt, now).SetProperty(l => l.Version, version), ct);
    }

    private static async Task DeleteOldAsync(DigiPayDbContext db, DateTime now, CancellationToken ct)
    {
        var before = now.AddMonths(-12);
        await db.MapPlaces.Where(p => p.Status == MapPlaceStatus.Rejected && p.RejectedAt < before).ExecuteDeleteAsync(ct);
        await db.MapReports.Where(r => r.ResolvedAt < before
                || (!db.MapListings.Any(l => l.Id == r.TargetId) && !db.MapPlaces.Any(p => p.Id == r.TargetId)))
            .ExecuteDeleteAsync(ct);
    }

    /// <summary>Real payments that were completed and not given back, in either currency.</summary>
    public static IQueryable<PaySession> Completed(DigiPayDbContext db) =>
        db.Sessions.Where(s => !s.Simulated && s.PaidAt != null && (s.Status == PaySessionStatus.Paid || s.Status == PaySessionStatus.Confirmed));
}
