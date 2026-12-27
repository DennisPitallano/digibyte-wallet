using DigiByte.Pay.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace DigiByte.Pay.Api.Services.Map;

/// <summary>What waits for an operator of the merchant map (specs/048 FR-035): the lists of the review page, and their total in the dashboard menu.</summary>
public static class MapQueue
{
    public static IQueryable<MapPlace> Suggestions(DigiPayDbContext db) => db.MapPlaces.AsNoTracking().Where(p => p.Status == MapPlaceStatus.Waiting);

    /// <summary>A report whose listing is gone waits only for the daily run to delete it.</summary>
    public static IQueryable<MapReport> Reports(DigiPayDbContext db) => db.MapReports.AsNoTracking().Where(r => r.ResolvedAt == null
        && (db.MapListings.Any(l => l.Id == r.TargetId) || db.MapPlaces.Any(p => p.Id == r.TargetId)));

    public static IQueryable<MapListing> ToLookOver(DigiPayDbContext db) => MapVisibility.Listings(db, asOperator: true).Where(l => l.ReviewedAt == null);

    /// <summary>Also those that have left the map since, so that a check can bring them back.</summary>
    public static IQueryable<MapPlace> DueCheck(DigiPayDbContext db, DateTime now)
    {
        var checkedBefore = now.AddMonths(-6);
        return db.MapPlaces.AsNoTracking().Where(p => p.Status == MapPlaceStatus.Approved && (p.CheckedAt == null || p.CheckedAt < checkedBefore));
    }

    public static IQueryable<MapListing> Hidden(DigiPayDbContext db) => db.MapListings.AsNoTracking().Where(l => l.HiddenAt != null);

    /// <summary>Everything there is something to do about. Of the hidden listings, only those whose merchant asked for another look.</summary>
    public static async Task<int> WaitingAsync(DigiPayDbContext db, DateTime now) =>
        await Suggestions(db).CountAsync() + await Reports(db).CountAsync() + await ToLookOver(db).CountAsync() + await DueCheck(db, now).CountAsync()
        + await Hidden(db).CountAsync(l => l.ReviewRequestedAt != null);
}
