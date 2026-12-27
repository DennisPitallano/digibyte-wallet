using System.Linq.Expressions;
using DigiByte.Pay.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace DigiByte.Pay.Api.Services.Map;

/// <summary>
/// The single place that decides what is on the public merchant map (specs/048 data-model, FR-019, FR-029, FR-039). Everything
/// public must start from these queries. Operators may look at the same map while it is closed.
/// </summary>
public static class MapVisibility
{
    private static readonly Expression<Func<PayStore, bool>> Payable = s =>
        s.Network == "mainnet" && !s.Id.StartsWith("sto_demo_")
        && ((s.Xpub != null && s.Xpub != "") || (s.ReceiveAddress != null && s.ReceiveAddress != ""));

    private static readonly Func<PayStore, bool> IsPayable = Payable.Compile();

    /// <summary>Whether a store may have a public listing: on mainnet, able to receive, and not a demo.</summary>
    public static bool CanBePublic(PayStore store) => IsPayable(store);

    public static Task<bool> IsOpenAsync(DigiPayDbContext db, CancellationToken ct = default) => db.MapSettings.AnyAsync(m => m.IsOpen, ct);

    public static IQueryable<MapListing> Listings(DigiPayDbContext db, bool asOperator = false)
    {
        var stores = db.Stores.Where(Payable);
        return db.MapListings.AsNoTracking().Where(l =>
            l.PublishedAt != null && l.LapsedAt == null && l.HiddenAt == null
            && stores.Any(s => s.Id == l.StoreId)
            && (asOperator || db.MapSettings.Any(m => m.IsOpen)));
    }

    public static IQueryable<MapPlace> Places(DigiPayDbContext db, DateTime now, bool asOperator = false)
    {
        var checkedSince = QuietSince(now);
        return db.MapPlaces.AsNoTracking().Where(p =>
            p.Status == MapPlaceStatus.Approved && p.CheckedAt >= checkedSince && p.Lat != null && p.Lon != null
            && (asOperator || db.MapSettings.Any(m => m.IsOpen)));
    }

    /// <summary>Anything not confirmed or checked since this time leaves the map: 6 months, and 30 days to react.</summary>
    public static DateTime QuietSince(DateTime now) => now.AddDays(-30).AddMonths(-6);
}
