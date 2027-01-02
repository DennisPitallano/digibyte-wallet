using System.Text.Json;
using DigiByte.Pay.Api.Auth;
using DigiByte.Pay.Api.Data;
using DigiByte.Pay.Api.Services;
using DigiByte.Pay.Api.Services.Map;
using Microsoft.EntityFrameworkCore;

namespace DigiByte.Pay.Api.Endpoints;

/// <summary>
/// The operators' side of the merchant map (specs/048 contracts/api.md). Everyone but an operator gets an empty 404, so request
/// bodies are read only after that check: a badly formed one must not answer 400 to a stranger.
/// </summary>
public static class MapOperatorEndpoints
{
    /// <summary>The longest list sent at once; the counts are always complete.</summary>
    public const int MaxItems = 100;

    private sealed record ActionRequest(Guid? Version, string? Reason);
    /// <summary>Fields left out stay as they are; an empty website removes it.</summary>
    private sealed record PlaceRequest(Guid? Version, string? Reason, double? Lat, double? Lon, string? Name, string? Category, string? Website, string? Country, string? Address,
        bool? Dgb, bool? Dd, bool SameAsChecked);
    private sealed record OpenRequest(bool? Open);
    private sealed record ResolveRequest(int? Count);

    public static RouteGroupBuilder MapMapOperatorEndpoints(this RouteGroupBuilder group)
    {
        group.MapGet("", async (HttpRequest http, DigiPayDbContext db, OperatorGate gate, DdSurfacesGate dd, AddressLookup lookup) =>
        {
            if (await gate.GetOperatorAsync(http, db) is null) return Results.NotFound();
            var (suggestions, reports, toLookOver) = (MapQueue.Suggestions(db), MapQueue.Reports(db), MapQueue.ToLookOver(db));
            var (dueCheck, hidden) = (MapQueue.DueCheck(db, DateTime.UtcNow), MapQueue.Hidden(db));
            return Results.Ok(new
            {
                Open = await MapVisibility.IsOpenAsync(db),
                AddressLookup = lookup.IsOn,
                Counts = new
                {
                    Suggestions = await suggestions.CountAsync(), Reports = await reports.CountAsync(), ToLookOver = await toLookOver.CountAsync(),
                    DueCheck = await dueCheck.CountAsync(), Hidden = await hidden.CountAsync(),
                },
                Suggestions = await SuggestionsAsync(db, await suggestions.OrderBy(p => p.CreatedAt).ThenBy(p => p.Id).Take(MaxItems).ToListAsync()),
                DueCheck = await PlaceItemsAsync(db, await dueCheck.OrderBy(p => p.CheckedAt).ThenBy(p => p.Id).Take(MaxItems).ToListAsync()),
                // By first publishing, which editing doesn't move, so nobody can stay at the end of the queue.
                ToLookOver = await ItemsAsync(db, dd, await toLookOver.OrderBy(l => l.PublishedAt).ThenBy(l => l.Id).Take(MaxItems).ToListAsync()),
                Reports = await ReportsAsync(db, dd, await reports.OrderBy(r => r.CreatedAt).ThenBy(r => r.Id).Take(MaxItems).ToListAsync()),
                Hidden = await ItemsAsync(db, dd, await hidden.OrderBy(l => l.HiddenAt).ThenBy(l => l.Id).Take(MaxItems).ToListAsync()),
            });
        });

        group.MapPost("/listings/{id}/{action}", async (string id, string action, HttpRequest http, DigiPayDbContext db, OperatorGate gate, DdSurfacesGate dd) =>
        {
            if (await gate.GetOperatorAsync(http, db) is not { } op) return Results.NotFound();
            if (action is not ("reviewed" or "hide" or "restore" or "remove-pictures")) return Results.NotFound();
            var body = await ReadAsync<ActionRequest>(http);
            var reason = MapListingRules.Reason(body?.Reason);
            if (reason is null && (action is "hide" or "remove-pictures" || !string.IsNullOrWhiteSpace(body?.Reason))) return Results.BadRequest(new { error = "invalid_field", field = "reason" });

            var listing = await db.MapListings.FirstOrDefaultAsync(l => l.Id == id);
            if (listing is null) return Results.NotFound();
            if (body?.Version != listing.Version) return await ChangedAsync(db, dd, id);

            var now = DateTime.UtcNow;
            switch (action)
            {
                case "reviewed":
                    if (listing.HiddenAt is not null) return Results.Conflict(new { error = "hidden" });
                    listing.ReviewedAt = now;
                    // Looked over without replacing the place it named: that was a no.
                    listing.ReplacesPlaceId = null;
                    await ApprovePicturesAsync(db, id, now);
                    break;
                // The rest of the listing stays as it is.
                case "remove-pictures":
                    var pictures = await db.MapPictures.Where(p => p.ListingId == id).ToListAsync();
                    if (pictures.Count == 0) return Results.Conflict(new { error = "no_pictures" });
                    db.MapPictures.RemoveRange(pictures);
                    listing.PicturesRefused = reason;
                    break;
                case "hide":
                    listing.HiddenAt ??= now;
                    listing.HiddenReason = reason;
                    listing.ReviewRequestedAt = null;
                    listing.ReviewedAt = now;
                    break;
                case "restore":
                    if (listing.HiddenAt is null) return Results.Conflict(new { error = "not_hidden" });
                    listing.HiddenAt = null;
                    listing.HiddenReason = null;
                    listing.ReviewRequestedAt = null;
                    listing.ReviewedAt = now;
                    await ApprovePicturesAsync(db, id, now);
                    break;
            }
            Record(db, op, action, reason, listing.Id, listing.MerchantId);
            // One save, so an action can't happen without its record.
            if (!await MapListingEndpoints.TrySaveAsync(db, listing)) return await ChangedAsync(db, dd, id);
            return Results.Ok((await ItemsAsync(db, dd, [listing]))[0]);
        });

        // Also one that nobody has looked over yet; apart from the lists, which would get very large with them.
        group.MapGet("/pictures/{id}", async (string id, HttpContext ctx, DigiPayDbContext db, OperatorGate gate) =>
        {
            if (await gate.GetOperatorAsync(ctx.Request, db) is null) return Results.NotFound();
            if ((await db.MapPictures.Where(p => p.Id == id).Select(p => p.Jpeg).FirstOrDefaultAsync()
                 ?? await db.MapPlacePictures.Where(p => p.Id == id).Select(p => p.Jpeg).FirstOrDefaultAsync()) is not { } jpeg) return Results.NotFound();
            ctx.Response.Headers.CacheControl = "no-store";
            ctx.Response.Headers.XContentTypeOptions = "nosniff";
            return Results.Bytes(jpeg, "image/jpeg");
        });

        // The owner's own listing takes the place of the community one (FR-033).
        group.MapPost("/listings/{id}/replace-place", async (string id, HttpRequest http, DigiPayDbContext db, OperatorGate gate, DdSurfacesGate dd) =>
        {
            if (await gate.GetOperatorAsync(http, db) is not { } op) return Results.NotFound();
            var body = await ReadAsync<ActionRequest>(http);
            var listing = await db.MapListings.FirstOrDefaultAsync(l => l.Id == id);
            if (listing is null) return Results.NotFound();
            if (body?.Version != listing.Version) return await ChangedAsync(db, dd, id);
            // Otherwise the business would be gone from the map altogether.
            if (!await MapVisibility.Listings(db, asOperator: true).AnyAsync(l => l.Id == id)) return Results.Conflict(new { error = "not_on_map" });
            var place = listing.ReplacesPlaceId is { } named ? await db.MapPlaces.FirstOrDefaultAsync(p => p.Id == named && p.Status == MapPlaceStatus.Approved) : null;
            if (place is null) return Results.Conflict(new { error = "no_place" });

            place.Status = MapPlaceStatus.Replaced;
            await DeletePicturesAsync(db, place.Id);
            place.Version = Guid.NewGuid();
            listing.ReplacesPlaceId = null;
            Record(db, op, "replace", MapListingRules.Reason(body.Reason), place.Id, listing.MerchantId);
            if (!await MapListingEndpoints.TrySaveAsync(db, listing)) return await ChangedAsync(db, dd, id);
            return Results.Ok((await ItemsAsync(db, dd, [listing]))[0]);
        });

        group.MapPost("/places/{id}/{action}", async (string id, string action, HttpRequest http, DigiPayDbContext db, OperatorGate gate) =>
        {
            if (await gate.GetOperatorAsync(http, db) is not { } op) return Results.NotFound();
            if (action is not ("approve" or "reject" or "remove" or "recheck" or "remove-pictures")) return Results.NotFound();
            var body = await ReadAsync<PlaceRequest>(http);
            var reason = MapListingRules.Reason(body?.Reason);
            if (reason is null && (action is "reject" or "remove" || !string.IsNullOrWhiteSpace(body?.Reason))) return Invalid("reason");

            var place = await db.MapPlaces.FirstOrDefaultAsync(p => p.Id == id);
            if (place is null) return Results.NotFound();
            if (body?.Version != place.Version) return await PlaceChangedAsync(db, id);
            // Only an approved place can be corrected, removed or checked again, only a waiting one rejected.
            var approved = place.Status == MapPlaceStatus.Approved;
            if (action switch { "approve" => !approved && place.Status != MapPlaceStatus.Waiting, "reject" => place.Status != MapPlaceStatus.Waiting, "remove-pictures" => !approved && place.Status != MapPlaceStatus.Waiting, _ => !approved })
                return Results.Conflict(new { error = "wrong_status" });

            var now = DateTime.UtcNow;
            switch (action)
            {
                case "approve":
                    if (body.Lat is not { } lat || body.Lon is not { } lon || !MapListingRules.IsPoint(lat, lon)) return Invalid("location");
                    var (clean, field) = MapPlaceRules.Check(new(body.Name ?? place.Name, body.Category ?? place.Category, body.Website ?? place.Website, body.Country ?? place.Country,
                        body.Address ?? place.Address, body.Dgb ?? place.AcceptsDgb, body.Dd ?? place.AcceptsDd));
                    if (field is not null) return Invalid(field);
                    if (!body.SameAsChecked)
                    {
                        var known = (await PlaceMatcher.AllAsync(db)).Where(m => m.Id != id && m is { Lat: not null, Lon: not null });
                        var same = PlaceMatcher.Similar(known, clean!.Name!, lat, lon, PlaceMatcher.PinKm);
                        if (same.Count > 0) return Results.Conflict(new { error = "maybe_same", matches = await MatchItemsAsync(db, same) });
                    }
                    (place.Name, place.Category, place.Website, place.Country, place.Address) = (clean!.Name!, clean.Category!, clean.Website, clean.Country!, clean.Address!);
                    (place.AcceptsDgb, place.AcceptsDd) = (clean.Dgb, clean.Dd);
                    // Five decimals are about a metre.
                    (place.Lat, place.Lon) = (Math.Round(lat, 5), Math.Round(lon, 5));
                    place.Status = MapPlaceStatus.Approved;
                    place.CheckedAt = now;
                    break;
                case "reject":
                    place.Status = MapPlaceStatus.Rejected;
                    place.RejectedAt = now;
                    await DeletePicturesAsync(db, id);
                    break;
                case "remove":
                    place.Status = MapPlaceStatus.Removed;
                    await DeletePicturesAsync(db, id);
                    break;
                case "recheck":
                    place.CheckedAt = now;
                    break;
                // Nobody can be told, so unlike for a merchant's listing no reason is needed.
                case "remove-pictures":
                    if (!await DeletePicturesAsync(db, id)) return Results.Conflict(new { error = "no_pictures" });
                    break;
            }
            place.Version = Guid.NewGuid();
            Record(db, op, action == "approve" && approved ? "correct" : action, reason, place.Id, null);
            try { await db.SaveChangesAsync(); }
            catch (DbUpdateConcurrencyException) { return await PlaceChangedAsync(db, id); }
            return Results.Ok((await PlaceItemsAsync(db, [place]))[0]);
        });

        group.MapPost("/reports/{id}/resolve", async (string id, HttpRequest http, DigiPayDbContext db, OperatorGate gate) =>
        {
            if (await gate.GetOperatorAsync(http, db) is not { } op) return Results.NotFound();
            if ((await ReadAsync<ResolveRequest>(http))?.Count is not { } seen) return Results.BadRequest(new { error = "invalid_field", field = "count" });
            var report = await db.MapReports.AsNoTracking().FirstOrDefaultAsync(r => r.Id == id && r.ResolvedAt == null);
            if (report is null) return Results.NotFound();
            var owner = await db.MapListings.Where(l => l.Id == report.TargetId).Select(l => l.MerchantId).FirstOrDefaultAsync();
            await using var transaction = await db.Database.BeginTransactionAsync();
            // The count the operator saw: a note that arrived since must not be closed unread.
            if (await db.MapReports.Where(r => r.Id == id && r.ResolvedAt == null && r.Count == seen)
                    .ExecuteUpdateAsync(u => u.SetProperty(r => r.ResolvedAt, DateTime.UtcNow)) == 0)
                return Results.Conflict(new { error = "changed" });
            Record(db, op, "resolve_report", report.Reason, report.TargetId, owner);
            await db.SaveChangesAsync();
            await transaction.CommitAsync();
            return Results.NoContent();
        });

        group.MapPut("/open", async (HttpRequest http, DigiPayDbContext db, OperatorGate gate) =>
        {
            if (await gate.GetOperatorAsync(http, db) is not { } op) return Results.NotFound();
            if ((await ReadAsync<OpenRequest>(http))?.Open is not { } open) return Results.BadRequest(new { error = "invalid_field", field = "open" });
            var settings = await db.MapSettings.FirstOrDefaultAsync();
            if (settings is null) db.MapSettings.Add(settings = new MapSettings());
            if (settings.IsOpen != open)
            {
                settings.IsOpen = open;
                settings.ChangedAt = DateTime.UtcNow;
                Record(db, op, open ? "open_map" : "close_map", null, null, null);
                await db.SaveChangesAsync();
            }
            return Results.Ok(new { open });
        });
        return group;
    }

    private static IResult Invalid(string field) => Results.BadRequest(new { error = "invalid_field", field });

    private static async Task<T?> ReadAsync<T>(HttpRequest http) where T : class
    {
        try { return await http.ReadFromJsonAsync<T>(); }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or BadHttpRequestException) { return null; }
    }

    private static void Record(DigiPayDbContext db, PayMerchant op, string action, string? reason, string? targetId, string? targetMerchantId) =>
        db.MapOperatorActions.Add(new MapOperatorAction
        {
            Id = $"act_{RandomId.New(16)}", OperatorMerchantId = op.Id, Action = action, Reason = reason, TargetId = targetId, TargetMerchantId = targetMerchantId,
        });

    /// <summary>The operator saw them with the listing: a new picture gives it a new version, which refuses an action on the old one.</summary>
    private static async Task ApprovePicturesAsync(DigiPayDbContext db, string listingId, DateTime now)
    {
        foreach (var picture in await db.MapPictures.Where(p => p.ListingId == listingId && p.ApprovedAt == null).ToListAsync()) picture.ApprovedAt = now;
    }

    /// <summary>With the place's next save. False when there are none.</summary>
    private static async Task<bool> DeletePicturesAsync(DigiPayDbContext db, string placeId)
    {
        var pictures = await db.MapPlacePictures.Where(p => p.PlaceId == placeId).ToListAsync();
        db.MapPlacePictures.RemoveRange(pictures);
        return pictures.Count > 0;
    }

    private static async Task<IResult> ChangedAsync(DigiPayDbContext db, DdSurfacesGate dd, string id)
    {
        db.ChangeTracker.Clear();
        var current = await db.MapListings.AsNoTracking().FirstOrDefaultAsync(l => l.Id == id);
        return current is null ? Results.NotFound() : Results.Conflict(new { error = "changed", current = (await ItemsAsync(db, dd, [current]))[0] });
    }

    private static async Task<IResult> PlaceChangedAsync(DigiPayDbContext db, string id)
    {
        db.ChangeTracker.Clear();
        var current = await db.MapPlaces.AsNoTracking().FirstOrDefaultAsync(p => p.Id == id);
        return current is null ? Results.NotFound() : Results.Conflict(new { error = "changed", current = (await PlaceItemsAsync(db, [current]))[0] });
    }

    private sealed record PictureItem(string Id, string Kind, bool Waiting);

    /// <summary>The pictures of these places, without the pictures themselves. Each waits for as long as its place does.</summary>
    private static async Task<ILookup<string, PictureItem>> PlacePicturesAsync(DigiPayDbContext db, IEnumerable<MapPlace> places)
    {
        var waiting = places.DistinctBy(p => p.Id).ToDictionary(p => p.Id, p => p.Status == MapPlaceStatus.Waiting);
        var ids = waiting.Keys.ToList();
        return (ids.Count == 0 ? [] : await db.MapPlacePictures.AsNoTracking().Where(p => ids.Contains(p.PlaceId)).Select(p => new { p.PlaceId, p.Id, p.Kind }).ToListAsync())
            .ToLookup(p => p.PlaceId, p => new PictureItem(p.Id, p.Kind, waiting[p.PlaceId]));
    }

    private static async Task<List<object>> PlaceItemsAsync(DigiPayDbContext db, IReadOnlyList<MapPlace> places)
    {
        var pictures = await PlacePicturesAsync(db, places);
        return places.Select(p => PlaceItem(p, pictures)).ToList();
    }

    private static object PlaceItem(MapPlace p, ILookup<string, PictureItem> pictures, List<object>? similar = null) => new
    {
        Pictures = pictures[p.Id],
        p.Id, p.Version, Kind = "place", p.Name, Cat = p.Category, p.Website, Cc = p.Country, p.Address, p.Town, p.TownLat, p.TownLon, p.Lat, p.Lon,
        Dgb = p.AcceptsDgb, Dd = p.AcceptsDd, p.ProofUrl, p.Status, p.CreatedAt, p.CheckedAt, Similar = similar ?? [],
        OnMap = p.Status == MapPlaceStatus.Approved && p.CheckedAt >= MapVisibility.QuietSince(DateTime.UtcNow),
    };

    /// <summary>Waiting places with whatever has a similar name around the same town, also what visitors can't see.</summary>
    private static async Task<List<object>> SuggestionsAsync(DigiPayDbContext db, IReadOnlyList<MapPlace> places)
    {
        if (places.Count == 0) return [];
        var known = await PlaceMatcher.AllAsync(db);
        var pictures = await PlacePicturesAsync(db, places);
        var items = new List<object>();
        foreach (var p in places)
            items.Add(PlaceItem(p, pictures, await MatchItemsAsync(db, PlaceMatcher.Similar(known.Where(m => m.Id != p.Id), p.Name, p.TownLat, p.TownLon, PlaceMatcher.TownKm).Take(3).ToList())));
        return items;
    }

    /// <summary>With whether a store keeps its address private, as approving the place would give it away, and with why a removed one was removed, which may be that its owner asked for it.</summary>
    private static async Task<List<object>> MatchItemsAsync(DigiPayDbContext db, IReadOnlyList<MapMatch> matches)
    {
        var removed = matches.Where(m => m.State == MapPlaceStatus.Removed).Select(m => m.Id).ToList();
        var reasons = removed.Count == 0 ? [] : (await db.MapOperatorActions.AsNoTracking().Where(a => a.Action == "remove" && removed.Contains(a.TargetId!)).ToListAsync())
            .GroupBy(a => a.TargetId!).ToDictionary(g => g.Key, g => g.MaxBy(a => a.CreatedAt)!.Reason);
        return matches.Select(m => (object)new { m.Id, m.Kind, m.Name, m.Address, m.Approx, m.State, Reason = reasons.GetValueOrDefault(m.Id) }).ToList();
    }

    /// <summary>What an operator sees: the public fields. For an approximate listing the exact address stays private to its merchant.</summary>
    private static async Task<List<object>> ItemsAsync(DigiPayDbContext db, DdSurfacesGate dd, IReadOnlyList<MapListing> listings)
    {
        var flagged = await OwnersWithHiddenAsync(db, listings.Select(l => l.MerchantId).Distinct().ToList());
        var storeIds = listings.Select(l => l.StoreId).ToList();
        var stores = await db.Stores.AsNoTracking().Where(s => storeIds.Contains(s.Id)).ToDictionaryAsync(s => s.Id);
        var named = listings.Where(l => l.ReplacesPlaceId != null).Select(l => l.ReplacesPlaceId!).ToList();
        var replaces = named.Count == 0 ? [] : await db.MapPlaces.AsNoTracking().Where(p => named.Contains(p.Id) && p.Status == MapPlaceStatus.Approved).ToDictionaryAsync(p => p.Id);
        var placePictures = await PlacePicturesAsync(db, replaces.Values);
        var listingIds = listings.Select(l => l.Id).ToList();
        var pictures = (await db.MapPictures.AsNoTracking().Where(p => listingIds.Contains(p.ListingId)).Select(p => new { p.ListingId, p.Id, p.Kind, Waiting = p.ApprovedAt == null }).ToListAsync())
            .ToLookup(p => p.ListingId, p => new PictureItem(p.Id, p.Kind, p.Waiting));
        return listings.Select(l => (object)new
        {
            Pictures = pictures[l.Id],
            l.Id, l.Version, l.Name, Cat = l.Category, l.Description, l.Website, l.Phone, Hours = MapListingRules.ParseHours(l.Hours), Tz = l.TimeZone,
            Cc = l.Country, Approx = l.Approximate, Address = l.PublicAddress, Lat = l.PublicLat, Lon = l.PublicLon,
            Dgb = stores.TryGetValue(l.StoreId, out var store) && MapListingEndpoints.AcceptsDgb(store),
            Dd = store is not null && MapListingEndpoints.AcceptsDd(store, dd),
            OnMap = l is { PublishedAt: not null, LapsedAt: null, HiddenAt: null } && store is not null && MapVisibility.CanBePublic(store),
            l.PublishedAt, l.HiddenAt, l.HiddenReason, l.ReviewRequestedAt,
            Replaces = l.ReplacesPlaceId is { } place && replaces.TryGetValue(place, out var p) ? PlaceItem(p, placePictures) : null,
            AccountHasHidden = flagged.TryGetValue(l.MerchantId, out var ids) && ids.Any(id => id != l.Id),
        }).ToList();
    }

    /// <summary>Reports with the listing or community place each is about, so that an operator can judge and hide it on the spot.</summary>
    private static async Task<List<object>> ReportsAsync(DigiPayDbContext db, DdSurfacesGate dd, IReadOnlyList<MapReport> reports)
    {
        var ids = reports.Select(r => r.TargetId).Distinct().ToList();
        var listings = await db.MapListings.AsNoTracking().Where(l => ids.Contains(l.Id)).ToListAsync();
        var items = listings.Zip(await ItemsAsync(db, dd, listings)).ToDictionary(x => x.First.Id, x => x.Second);
        var places = await db.MapPlaces.AsNoTracking().Where(p => ids.Contains(p.Id)).ToDictionaryAsync(p => p.Id);
        var pictures = await PlacePicturesAsync(db, places.Values);
        return reports.Select(r => (object)new
        {
            r.Id, r.Reason, r.Count, Notes = MapReportIntake.NotesOf(r.Notes), r.CreatedAt, r.LastReportedAt, Listing = items.GetValueOrDefault(r.TargetId),
            Place = places.TryGetValue(r.TargetId, out var place) ? PlaceItem(place, pictures) : null,
        }).ToList();
    }

    /// <summary>For each account, its hidden listings, including those that went with a deleted store (FR-026).</summary>
    private static async Task<Dictionary<string, HashSet<string>>> OwnersWithHiddenAsync(DigiPayDbContext db, List<string> merchantIds)
    {
        var existing = await db.MapListings.AsNoTracking().Where(l => merchantIds.Contains(l.MerchantId)).Select(l => new { l.Id, l.MerchantId, l.HiddenAt }).ToListAsync();
        var past = await db.MapOperatorActions.AsNoTracking()
            .Where(a => a.TargetMerchantId != null && merchantIds.Contains(a.TargetMerchantId) && (a.Action == "hide" || a.Action == "restore"))
            .Select(a => new { a.TargetId, a.TargetMerchantId, a.Action, a.CreatedAt }).ToListAsync();
        var here = existing.Select(l => l.Id).ToHashSet();
        return existing.Where(l => l.HiddenAt != null).Select(l => (Owner: l.MerchantId, l.Id))
            .Concat(past.GroupBy(a => (Owner: a.TargetMerchantId!, Id: a.TargetId!))
                .Where(g => !here.Contains(g.Key.Id) && g.MaxBy(a => a.CreatedAt)!.Action == "hide").Select(g => g.Key))
            .GroupBy(x => x.Owner).ToDictionary(g => g.Key, g => g.Select(x => x.Id).ToHashSet());
    }
}
