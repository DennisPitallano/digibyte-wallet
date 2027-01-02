using DigiByte.Pay.Api.Auth;
using DigiByte.Pay.Api.Data;
using DigiByte.Pay.Api.Services;
using DigiByte.Pay.Api.Services.Map;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace DigiByte.Pay.Api.Endpoints;

/// <summary>
/// A merchant's own listing on the public merchant map (specs/048 contracts/api.md), and the help with finding its place. Audit
/// entries name the store and what happened, never the address.
/// </summary>
public static class MapListingEndpoints
{
    public static RouteGroupBuilder MapMapListingEndpoints(this RouteGroupBuilder group)
    {
        group.MapGet("/{storeId}/map-listing", async (string storeId, HttpRequest http, DigiPayDbContext db, DdSurfacesGate dd, AddressLookup lookup) =>
        {
            var (store, listing, error) = await LoadAsync(storeId, http, db);
            return error ?? Results.Ok(await StateAsync(db, store!, listing, dd, lookup));
        });

        group.MapPut("/{storeId}/map-listing", async (string storeId, MapListingInput body, HttpRequest http, DigiPayDbContext db,
            DdSurfacesGate dd, AddressLookup lookup, PlaceIndex places, AuditLogger audit) =>
        {
            var (store, listing, error) = await LoadAsync(storeId, http, db);
            if (error is not null) return error;
            if (body.Publish && listing?.HiddenAt is not null) return Conflict("hidden");
            if (body.Publish && !MapVisibility.CanBePublic(store!)) return Conflict("not_eligible");

            var wasPublished = listing?.PublishedAt is not null;
            var (clean, field) = MapListingRules.Check(body, places.TimeZones, complete: body.Publish || wasPublished);
            if (clean is null) return Results.BadRequest(new { error = "invalid_field", field });

            if (listing is null)
            {
                listing = new MapListing { Id = $"lst_{RandomId.New(16)}", StoreId = store!.Id, MerchantId = store.MerchantId };
                db.MapListings.Add(listing);
            }
            var before = Shown(listing);
            Apply(listing, clean, places);
            var now = DateTime.UtcNow;
            if (clean.Publish)
            {
                if (!wasPublished) listing.ReviewedAt = null;
                listing.PublishedAt ??= now;
                listing.LapsedAt = null;
            }
            if (Shown(listing) != before) listing.ReviewedAt = null;
            if (listing.PublishedAt is not null) listing.ConfirmedAt = now;
            if (!await TrySaveAsync(db, listing)) return Conflict("changed");

            if (clean.Publish && !wasPublished)
                await audit.LogAsync(store!.MerchantId, "map.publish", "Store", store.Id, $"Put store \"{store.Name}\" on the merchant map");
            else if (wasPublished)
                await audit.LogAsync(store!.MerchantId, "map.update", "Store", store.Id, $"Changed the merchant map listing of store \"{store.Name}\"");
            return Results.Ok(await StateAsync(db, store!, listing, dd, lookup));
        });

        group.MapDelete("/{storeId}/map-listing", async (string storeId, HttpRequest http, DigiPayDbContext db, AuditLogger audit) =>
        {
            var (store, listing, error) = await LoadAsync(storeId, http, db);
            if (error is not null) return error;
            if (listing is null) return Results.NoContent();
            // The row stays, without content, so that a hidden listing is still hidden when it is filled in again.
            Clear(listing);
            db.MapPictures.RemoveRange(await db.MapPictures.Where(p => p.ListingId == listing.Id).ToListAsync());
            if (!await TrySaveAsync(db, listing)) return Conflict("changed");
            await audit.LogAsync(store!.MerchantId, "map.remove", "Store", store.Id, $"Took store \"{store.Name}\" off the merchant map");
            return Results.NoContent();
        });

        // Saved at once, apart from the form, and public only after an operator has looked it over.
        group.MapPut("/{storeId}/map-listing/pictures/{kind}", async (string storeId, string kind, PictureInput body, HttpRequest http, DigiPayDbContext db,
            DdSurfacesGate dd, AddressLookup lookup, AuditLogger audit) =>
        {
            var (store, listing, error) = await LoadAsync(storeId, http, db);
            if (error is not null) return error;
            if (MapPictureRules.SizeOf(kind) is null) return Results.NotFound();
            if (MapPictureRules.Clean(body.Jpeg, kind) is not { } jpeg) return Results.BadRequest(new { error = "invalid_field", field = "jpeg" });
            if (listing is null)
            {
                listing = new MapListing { Id = $"lst_{RandomId.New(16)}", StoreId = store!.Id, MerchantId = store.MerchantId };
                db.MapListings.Add(listing);
            }
            db.MapPictures.RemoveRange(await db.MapPictures.Where(p => p.ListingId == listing.Id && p.Kind == kind).ToListAsync());
            db.MapPictures.Add(new MapPicture { Id = $"pic_{RandomId.New(16)}", ListingId = listing.Id, Kind = kind, Jpeg = jpeg });
            listing.ReviewedAt = null;
            listing.PicturesRefused = null;
            try { if (!await TrySaveAsync(db, listing)) return Conflict("changed"); }
            // Another upload of the same kind was faster.
            catch (DbUpdateException) { return Conflict("changed"); }
            await audit.LogAsync(store!.MerchantId, "map.picture", "Store", store.Id, $"Added a {kind} to the merchant map listing of store \"{store.Name}\"");
            return Results.Ok(await StateAsync(db, store, listing, dd, lookup));
        }).WithMetadata(new RequestSizeLimitAttribute(MapPictureRules.MaxBytes * 2));

        group.MapDelete("/{storeId}/map-listing/pictures/{kind}", async (string storeId, string kind, HttpRequest http, DigiPayDbContext db,
            DdSurfacesGate dd, AddressLookup lookup, AuditLogger audit) =>
        {
            var (store, listing, error) = await LoadAsync(storeId, http, db);
            if (error is not null) return error;
            var old = listing is null ? [] : await db.MapPictures.Where(p => p.ListingId == listing.Id && p.Kind == kind).ToListAsync();
            if (old.Count > 0)
            {
                db.MapPictures.RemoveRange(old);
                if (!await TrySaveAsync(db, listing!)) return Conflict("changed");
                await audit.LogAsync(store!.MerchantId, "map.picture_remove", "Store", store.Id, $"Removed the {kind} from the merchant map listing of store \"{store.Name}\"");
            }
            return Results.Ok(await StateAsync(db, store!, listing, dd, lookup));
        });

        group.MapPost("/{storeId}/map-listing/confirm", async (string storeId, HttpRequest http, DigiPayDbContext db,
            DdSurfacesGate dd, AddressLookup lookup, AuditLogger audit) =>
        {
            var (store, listing, error) = await LoadAsync(storeId, http, db);
            if (error is not null) return error;
            if (listing?.PublishedAt is null) return Conflict("not_published");
            listing.ConfirmedAt = DateTime.UtcNow;
            listing.LapsedAt = null;
            if (!await TrySaveAsync(db, listing)) return Conflict("changed");
            await audit.LogAsync(store!.MerchantId, "map.confirm", "Store", store.Id, $"Confirmed the merchant map listing of store \"{store.Name}\"");
            return Results.Ok(await StateAsync(db, store, listing, dd, lookup));
        });

        // "This is the same place": the owner's listing should replace a community one. An operator decides (FR-033).
        group.MapPost("/{storeId}/map-listing/same-place", async (string storeId, SamePlaceRequest body, HttpRequest http, DigiPayDbContext db,
            DdSurfacesGate dd, AddressLookup lookup, AuditLogger audit) =>
        {
            var (store, listing, error) = await LoadAsync(storeId, http, db);
            if (error is not null) return error;
            if (listing is not { PublishedAt: not null, LapsedAt: null, HiddenAt: null }) return Conflict("not_published");
            if (body.PlaceId is not null && (await SamePlacesAsync(db, listing)).All(p => p.Id != body.PlaceId)) return Results.NotFound(new { error = "place not found" });
            if (listing.ReplacesPlaceId != body.PlaceId)
            {
                listing.ReplacesPlaceId = body.PlaceId;
                if (body.PlaceId is not null) listing.ReviewedAt = null;
                if (!await TrySaveAsync(db, listing)) return Conflict("changed");
                await audit.LogAsync(store!.MerchantId, "map.same_place", "Store", store.Id, body.PlaceId is null
                    ? $"Took back that store \"{store.Name}\" is a place suggested by the community"
                    : $"Said that store \"{store.Name}\" is a place suggested by the community");
            }
            return Results.Ok(await StateAsync(db, store!, listing, dd, lookup));
        });

        group.MapPost("/{storeId}/map-listing/request-review", async (string storeId, HttpRequest http, DigiPayDbContext db,
            DdSurfacesGate dd, AddressLookup lookup, AuditLogger audit) =>
        {
            var (store, listing, error) = await LoadAsync(storeId, http, db);
            if (error is not null) return error;
            if (listing?.HiddenAt is null) return Conflict("not_hidden");
            if (listing.ReviewRequestedAt is null)
            {
                listing.ReviewRequestedAt = DateTime.UtcNow;
                if (!await TrySaveAsync(db, listing)) return Conflict("changed");
                await audit.LogAsync(store!.MerchantId, "map.request_review", "Store", store.Id, $"Asked for another look at the hidden listing of store \"{store.Name}\"");
            }
            return Results.Ok(await StateAsync(db, store!, listing, dd, lookup));
        });
        return group;
    }

    /// <summary>Finding a place. Bodies, not addresses, carry what was typed or pointed at, so it stays out of request logs.</summary>
    public static RouteGroupBuilder MapMapLocationEndpoints(this RouteGroupBuilder group)
    {
        group.MapPost("/find-address", async (FindRequest body, HttpRequest http, DigiPayDbContext db, AddressLookup lookup, CancellationToken ct) =>
        {
            var (caller, error) = await CallerAsync(http, db);
            if (error is not null) return error;
            if (body.Q?.Trim().Length is not (>= AddressLookup.MinQuery and <= AddressLookup.MaxQuery)) return Results.BadRequest(new { error = "invalid_field", field = "q" });
            var (status, found) = await lookup.FindAsync(caller!.Merchant.Id, body.Q, ct);
            return status switch
            {
                AddressLookupStatus.TooMany => Results.Json(new { error = "too_many_requests" }, statusCode: StatusCodes.Status429TooManyRequests),
                AddressLookupStatus.Unavailable => Results.Json(new { error = "lookup_unavailable" }, statusCode: StatusCodes.Status503ServiceUnavailable),
                _ => Results.Ok(found),
            };
        });

        // DigiPay's own list of towns; nothing leaves the server.
        group.MapPost("/find-town", async (FindRequest body, HttpRequest http, DigiPayDbContext db, PlaceIndex places) =>
        {
            var (_, error) = await CallerAsync(http, db);
            if (error is not null) return error;
            if (!PlaceIndex.IsValidQuery(body.Q)) return Results.BadRequest(new { error = "invalid_field", field = "q" });
            return Results.Ok(places.Search(body.Q!).Select(p => new { p.Name, p.Region, cc = p.Country, p.Lat, p.Lon, p.IsCountry }));
        });

        // What a pin means: its country and time zone, and what an approximate listing would show.
        group.MapPost("/near", async (NearRequest body, HttpRequest http, DigiPayDbContext db, PlaceIndex places) =>
        {
            var (_, error) = await CallerAsync(http, db);
            if (error is not null) return error;
            if (body.Lat is not { } lat || body.Lon is not { } lon || !MapListingRules.IsPoint(lat, lon)) return Results.BadRequest(new { error = "invalid_field", field = "location" });
            var near = places.Nearest(lat, lon, body.Country) ?? places.Nearest(lat, lon);
            var area = MapArea.Of(places, lat, lon);
            return Results.Ok(new
            {
                near.Country, near.TimeZone, TimeZones = places.TimeZonesOf(near.Country).Order(StringComparer.Ordinal),
                Area = area.Name, AreaLat = area.Lat, AreaLon = area.Lon,
            });
        });
        return group;
    }

    private static IResult Conflict(string error) => Results.Conflict(new { error });

    /// <summary>The signed-in merchant or their merchant key. Tablet keys are refused, those without a store too.</summary>
    private static async Task<(ApiCaller? Caller, IResult? Error)> CallerAsync(HttpRequest http, DigiPayDbContext db) =>
        await MerchantAuthenticator.GetCallerAsync(http, db) switch
        {
            null => (null, Results.Unauthorized()),
            { IsPosKey: true } => (null, Results.Json(new { error = ApiCaller.NotForPosKeys }, statusCode: StatusCodes.Status403Forbidden)),
            var caller => (caller, null),
        };

    private static async Task<(PayStore? Store, MapListing? Listing, IResult? Error)> LoadAsync(string storeId, HttpRequest http, DigiPayDbContext db)
    {
        var (caller, error) = await CallerAsync(http, db);
        if (error is not null) return (null, null, error);
        var store = await db.Stores.AsNoTracking().FirstOrDefaultAsync(s => s.Id == storeId && s.MerchantId == caller!.Merchant.Id);
        if (store is null) return (null, null, Results.NotFound(new { error = "store not found" }));
        return (store, await db.MapListings.FirstOrDefaultAsync(l => l.StoreId == storeId), null);
    }

    /// <summary>False when someone else changed the listing in the meantime.</summary>
    internal static async Task<bool> TrySaveAsync(DigiPayDbContext db, MapListing listing)
    {
        listing.Version = Guid.NewGuid();
        try
        {
            await db.SaveChangesAsync();
            return true;
        }
        // A new listing fails only when another request has just added the store's one.
        catch (DbUpdateException ex) when (ex is DbUpdateConcurrencyException || db.Entry(listing).State is EntityState.Added)
        {
            return false;
        }
    }

    // A change to any of these puts the listing back in the operators' queue (FR-038).
    private static (string, bool, string?, double?, double?, string) Shown(MapListing l) =>
        (l.Name, l.Approximate, l.PublicAddress, l.PublicLat, l.PublicLon, l.Country);

    private static void Apply(MapListing listing, MapListingInput input, PlaceIndex places)
    {
        listing.Name = input.Name!;
        listing.Category = input.Category!;
        listing.Description = input.Description;
        listing.Website = input.Website;
        listing.Phone = input.Phone;
        listing.Hours = MapListingRules.SerializeHours(input.Hours);
        listing.TimeZone = input.TimeZone;
        listing.Country = input.Country!;
        listing.Address = input.Address;
        listing.Lat = input.Lat;
        listing.Lon = input.Lon;
        listing.Approximate = input.Approximate;
        listing.ShowRecentlyPaid = input.ShowRecentlyPaid;
        if (!input.ShowRecentlyPaid) listing.RecentlyPaid = false;

        if (input is { Approximate: true, Lat: { } lat, Lon: { } lon })
            (listing.PublicLat, listing.PublicLon, listing.PublicAddress) = MapArea.Of(places, lat, lon);
        else
            (listing.PublicLat, listing.PublicLon, listing.PublicAddress) = input.Approximate ? (null, null, null) : (input.Lat, input.Lon, input.Address);
    }

    private static void Clear(MapListing listing)
    {
        listing.Name = listing.Country = "";
        listing.Category = MapCategory.Other;
        listing.Description = listing.Website = listing.Phone = listing.Hours = listing.TimeZone = null;
        listing.Address = listing.PublicAddress = null;
        listing.Lat = listing.Lon = listing.PublicLat = listing.PublicLon = null;
        listing.Approximate = listing.ShowRecentlyPaid = listing.RecentlyPaid = false;
        listing.PublishedAt = listing.ConfirmedAt = listing.LapsedAt = listing.ReviewedAt = null;
        listing.ReplacesPlaceId = listing.PicturesRefused = null;
    }

    private static async Task<object> StateAsync(DigiPayDbContext db, PayStore store, MapListing? l, DdSurfacesGate dd, AddressLookup lookup)
    {
        var blockers = new List<string>();
        if (store.Network != "mainnet") blockers.Add("testnet");
        if (string.IsNullOrEmpty(store.Xpub) && string.IsNullOrEmpty(store.ReceiveAddress)) blockers.Add("no_receive");
        var pictures = l is null ? [] : await db.MapPictures.AsNoTracking().Where(p => p.ListingId == l.Id).ToListAsync();
        object? Picture(string kind) => pictures.Find(p => p.Kind == kind) is { } p ? new { p.Jpeg, Waiting = p.ApprovedAt is null } : null;
        return new
        {
            Logo = Picture(MapPicture.Logo), Photo = Picture(MapPicture.Photo), l?.PicturesRefused,
            State = l switch
            {
                { HiddenAt: not null } => "hidden",
                { PublishedAt: null } or null => "draft",
                { LapsedAt: not null } => "lapsed",
                _ => "published",
            },
            l?.HiddenReason,
            ReviewRequested = l?.ReviewRequestedAt is not null,
            ConfirmDue = l is { PublishedAt: not null, LapsedAt: null, HiddenAt: null } && await IsQuietAsync(db, l),
            MapOpen = await MapVisibility.IsOpenAsync(db),
            Blockers = blockers,
            AddressLookup = lookup.IsOn,
            Dgb = AcceptsDgb(store),
            Dd = AcceptsDd(store, dd),
            SamePlaces = l is null ? [] : (await SamePlacesAsync(db, l)).Select(p => new { p.Id, p.Name, p.Address, Chosen = p.Id == l.ReplacesPlaceId }),
            Listing = new
            {
                Id = l?.PublishedAt is null ? null : l.Id,
                Name = string.IsNullOrEmpty(l?.Name) ? (store.Name.Length <= MapListingRules.MaxName ? store.Name : store.Name[..MapListingRules.MaxName].TrimEnd()) : l.Name,
                Category = string.IsNullOrEmpty(l?.Name) ? null : l.Category,
                l?.Description, l?.Website, l?.Phone, Hours = MapListingRules.ParseHours(l?.Hours), l?.TimeZone, l?.Country,
                l?.Address, l?.Lat, l?.Lon, Approximate = l?.Approximate ?? false, ShowRecentlyPaid = l?.ShowRecentlyPaid ?? false, RecentlyPaid = l?.RecentlyPaid ?? false,
            },
        };
    }

    /// <summary>Community places that may be this store: on the map now, and with a similar name in the area or right at its pin.</summary>
    private static async Task<List<MapMatch>> SamePlacesAsync(DigiPayDbContext db, MapListing l)
    {
        if (l is not { PublishedAt: not null, LapsedAt: null, HiddenAt: null, PublicLat: { } lat, PublicLon: { } lon }) return [];
        var places = (await PlaceMatcher.PublicAsync(db, DateTime.UtcNow, asOperator: false, lat, PlaceMatcher.TownKm, default)).Where(m => m.Kind == "place").ToList();
        return [.. PlaceMatcher.Similar(places, l.Name, lat, lon, PlaceMatcher.TownKm)
            .Concat(places.Where(m => PlaceMatcher.Km(lat, lon, m.Lat!.Value, m.Lon!.Value) <= PlaceMatcher.PinKm))
            .DistinctBy(m => m.Id).Take(3)];
    }

    // FR-020: what the store really takes, not what the merchant types.
    internal static bool AcceptsDgb(PayStore store) => !string.IsNullOrEmpty(store.Xpub) || !string.IsNullOrEmpty(store.ReceiveAddress);
    internal static bool AcceptsDd(PayStore store, DdSurfacesGate dd) => dd.Enabled && store is { DigiDollarEnabled: true, DdAccountKey: not null };

    /// <summary>6 months without publishing, editing, confirming or a completed payment (data-model, "Lapse clock").</summary>
    private static async Task<bool> IsQuietAsync(DigiPayDbContext db, MapListing listing)
    {
        var since = DateTime.UtcNow.AddMonths(-6);
        return listing.PublishedAt < since && (listing.ConfirmedAt is null || listing.ConfirmedAt < since)
            && !await MapDailyJob.Completed(db).AnyAsync(s => s.StoreId == listing.StoreId && s.PaidAt >= since);
    }
}

public sealed record PictureInput(byte[]? Jpeg);
public sealed record SamePlaceRequest(string? PlaceId);
public sealed record FindRequest(string? Q);
public sealed record NearRequest(double? Lat, double? Lon, string? Country);
