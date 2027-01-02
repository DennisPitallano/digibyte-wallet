using System.Security.Cryptography;
using System.Text.Json;
using DigiByte.Pay.Api.Data;
using DigiByte.Pay.Api.Endpoints;
using Microsoft.EntityFrameworkCore;

namespace DigiByte.Pay.Api.Services.Map;

/// <summary>One place on the public map, as every visitor gets it (specs/048 contracts/api.md). Only published fields belong here.</summary>
public sealed record MapItem(string Id, string Kind, string Name, string Cat, double Lat, double Lon, bool Approx, string Cc, bool Dgb, bool Dd, bool Paid, bool New,
    Dictionary<string, string[]?>? Hours, string? Tz, string? Logo = null, string? Photo = null);

public sealed record MapList(byte[] Json, string ETag);

/// <summary>
/// The whole public list, built at most once a minute however many visitors ask. A removed or hidden listing is therefore gone
/// from here within a minute (FR-022 allows five, counting the copies in Pay.Web and the browser).
/// </summary>
public sealed class MapSnapshot(IServiceScopeFactory scopes, TimeProvider? clock = null)
{
    private static readonly TimeSpan MaxAge = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan NewFor = TimeSpan.FromDays(30);

    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private readonly SemaphoreSlim _building = new(1, 1);
    private MapList? _list;
    private long _builtAt;

    /// <summary>The shared list. Ask only while the map is open.</summary>
    public async Task<MapList> GetAsync(CancellationToken ct)
    {
        if (Fresh() is { } ready) return ready;
        await _building.WaitAsync(ct);
        try
        {
            if (Fresh() is { } built) return built;
            await using var scope = scopes.CreateAsyncScope();
            var started = _clock.GetTimestamp();
            var list = await BuildAsync(scope.ServiceProvider.GetRequiredService<DigiPayDbContext>(), scope.ServiceProvider.GetRequiredService<DdSurfacesGate>(), asOperator: false, ct);
            // Unchanged content keeps its copy, so visitors who have it aren't sent it again.
            if (_list?.ETag != list.ETag) _list = list;
            _builtAt = started;
            return _list!;
        }
        finally { _building.Release(); }
    }

    private MapList? Fresh() => _list is { } list && _clock.GetElapsedTime(_builtAt) < MaxAge ? list : null;

    /// <summary>Builds the list now. For an operator's look at the closed map it is never kept.</summary>
    public async Task<MapList> BuildAsync(DigiPayDbContext db, DdSurfacesGate dd, bool asOperator, CancellationToken ct)
    {
        var now = _clock.GetUtcNow().UtcDateTime;
        var rows = await (from l in MapVisibility.Listings(db, asOperator)
                          join s in db.Stores.AsNoTracking() on l.StoreId equals s.Id
                          where l.PublicLat != null && l.PublicLon != null
                          orderby l.Id
                          select new { Listing = l, Store = s }).ToListAsync(ct);
        var places = await MapVisibility.Places(db, now, asOperator).OrderBy(p => p.Id).ToListAsync(ct);
        var pictures = await MapPictureRules.ApprovedAsync(db, null, ct);
        List<MapItem> items = [.. rows.Select(r => ToItem(r.Listing, r.Store, dd, now, pictures.GetValueOrDefault(r.Listing.Id))), .. places.Select(p => ToItem(p, now, pictures.GetValueOrDefault(p.Id)))];
        var content = JsonSerializer.SerializeToUtf8Bytes(items, JsonSerializerOptions.Web);
        return new(JsonSerializer.SerializeToUtf8Bytes(new
        {
            BuiltAt = now,
            Stores = items.Count,
            Countries = items.Select(i => i.Cc).Distinct().Count(),
            Items = items,
        }, JsonSerializerOptions.Web), $"\"{Convert.ToHexStringLower(SHA256.HashData(content))[..32]}\"");
    }

    public MapItem ToItem(MapListing l, PayStore store, DdSurfacesGate dd, PictureIds? pictures) => ToItem(l, store, dd, _clock.GetUtcNow().UtcDateTime, pictures);

    public MapItem ToItem(MapPlace place, PictureIds? pictures) => ToItem(place, _clock.GetUtcNow().UtcDateTime, pictures);

    /// <summary>A community place: DigiPay sees no payments there, so it never has the paid mark (FR-032).</summary>
    private static MapItem ToItem(MapPlace p, DateTime now, PictureIds? pictures) => new(
        p.Id, "place", p.Name, p.Category, p.Lat!.Value, p.Lon!.Value, false, p.Country, p.AcceptsDgb, p.AcceptsDd, Paid: false, p.CreatedAt > now - NewFor, null, null, pictures?.Logo, pictures?.Photo);

    private static MapItem ToItem(MapListing l, PayStore store, DdSurfacesGate dd, DateTime now, PictureIds? pictures) => new(
        l.Id, "store", l.Name, l.Category, l.PublicLat!.Value, l.PublicLon!.Value, l.Approximate, l.Country,
        MapListingEndpoints.AcceptsDgb(store), MapListingEndpoints.AcceptsDd(store, dd), l is { ShowRecentlyPaid: true, RecentlyPaid: true },
        l.PublishedAt > now - NewFor, MapListingRules.ParseHours(l.Hours), l.TimeZone, pictures?.Logo, pictures?.Photo);
}
