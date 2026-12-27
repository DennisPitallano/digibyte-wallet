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
    private sealed record OpenRequest(bool? Open);
    private sealed record ResolveRequest(int? Count);

    public static RouteGroupBuilder MapMapOperatorEndpoints(this RouteGroupBuilder group)
    {
        group.MapGet("", async (HttpRequest http, DigiPayDbContext db, OperatorGate gate, DdSurfacesGate dd) =>
        {
            if (await gate.GetOperatorAsync(http, db) is null) return Results.NotFound();
            var toLookOver = MapVisibility.Listings(db, asOperator: true).Where(l => l.ReviewedAt == null);
            var hidden = db.MapListings.AsNoTracking().Where(l => l.HiddenAt != null);
            // A report whose listing is gone waits only for the daily run to delete it.
            var reports = db.MapReports.AsNoTracking().Where(r => r.ResolvedAt == null
                && (db.MapListings.Any(l => l.Id == r.TargetId) || db.MapPlaces.Any(p => p.Id == r.TargetId)));
            return Results.Ok(new
            {
                Open = await MapVisibility.IsOpenAsync(db),
                Counts = new { ToLookOver = await toLookOver.CountAsync(), Reports = await reports.CountAsync(), Hidden = await hidden.CountAsync() },
                // By first publishing, which editing doesn't move, so nobody can stay at the end of the queue.
                ToLookOver = await ItemsAsync(db, dd, await toLookOver.OrderBy(l => l.PublishedAt).ThenBy(l => l.Id).Take(MaxItems).ToListAsync()),
                Reports = await ReportsAsync(db, dd, await reports.OrderBy(r => r.CreatedAt).ThenBy(r => r.Id).Take(MaxItems).ToListAsync()),
                Hidden = await ItemsAsync(db, dd, await hidden.OrderBy(l => l.HiddenAt).ThenBy(l => l.Id).Take(MaxItems).ToListAsync()),
            });
        });

        group.MapPost("/listings/{id}/{action}", async (string id, string action, HttpRequest http, DigiPayDbContext db, OperatorGate gate, DdSurfacesGate dd) =>
        {
            if (await gate.GetOperatorAsync(http, db) is not { } op) return Results.NotFound();
            if (action is not ("reviewed" or "hide" or "restore")) return Results.NotFound();
            var body = await ReadAsync<ActionRequest>(http);
            var reason = MapListingRules.Reason(body?.Reason);
            if (reason is null && (action == "hide" || !string.IsNullOrWhiteSpace(body?.Reason))) return Results.BadRequest(new { error = "invalid_field", field = "reason" });

            var listing = await db.MapListings.FirstOrDefaultAsync(l => l.Id == id);
            if (listing is null) return Results.NotFound();
            if (body?.Version != listing.Version) return await ChangedAsync(db, dd, id);

            var now = DateTime.UtcNow;
            switch (action)
            {
                case "reviewed":
                    if (listing.HiddenAt is not null) return Results.Conflict(new { error = "hidden" });
                    listing.ReviewedAt = now;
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
                    break;
            }
            Record(db, op, action, reason, listing.Id, listing.MerchantId);
            // One save, so an action can't happen without its record.
            if (!await MapListingEndpoints.TrySaveAsync(db, listing)) return await ChangedAsync(db, dd, id);
            return Results.Ok((await ItemsAsync(db, dd, [listing]))[0]);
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

    private static async Task<IResult> ChangedAsync(DigiPayDbContext db, DdSurfacesGate dd, string id)
    {
        db.ChangeTracker.Clear();
        var current = await db.MapListings.AsNoTracking().FirstOrDefaultAsync(l => l.Id == id);
        return current is null ? Results.NotFound() : Results.Conflict(new { error = "changed", current = (await ItemsAsync(db, dd, [current]))[0] });
    }

    /// <summary>What an operator sees: the public fields. For an approximate listing the exact address stays private to its merchant.</summary>
    private static async Task<List<object>> ItemsAsync(DigiPayDbContext db, DdSurfacesGate dd, IReadOnlyList<MapListing> listings)
    {
        var flagged = await OwnersWithHiddenAsync(db, listings.Select(l => l.MerchantId).Distinct().ToList());
        var storeIds = listings.Select(l => l.StoreId).ToList();
        var stores = await db.Stores.AsNoTracking().Where(s => storeIds.Contains(s.Id)).ToDictionaryAsync(s => s.Id);
        return listings.Select(l => (object)new
        {
            l.Id, l.Version, l.Name, Cat = l.Category, l.Description, l.Website, l.Phone, Hours = MapListingRules.ParseHours(l.Hours), Tz = l.TimeZone,
            Cc = l.Country, Approx = l.Approximate, Address = l.PublicAddress, Lat = l.PublicLat, Lon = l.PublicLon,
            Dgb = stores.TryGetValue(l.StoreId, out var store) && MapListingEndpoints.AcceptsDgb(store),
            Dd = store is not null && MapListingEndpoints.AcceptsDd(store, dd),
            OnMap = l is { PublishedAt: not null, LapsedAt: null, HiddenAt: null } && store is not null && MapVisibility.CanBePublic(store),
            l.PublishedAt, l.HiddenAt, l.HiddenReason, l.ReviewRequestedAt,
            AccountHasHidden = flagged.TryGetValue(l.MerchantId, out var ids) && ids.Any(id => id != l.Id),
        }).ToList();
    }

    /// <summary>Reports with the listing each is about, so that an operator can judge and hide it on the spot.</summary>
    private static async Task<List<object>> ReportsAsync(DigiPayDbContext db, DdSurfacesGate dd, IReadOnlyList<MapReport> reports)
    {
        var ids = reports.Select(r => r.TargetId).Distinct().ToList();
        var listings = await db.MapListings.AsNoTracking().Where(l => ids.Contains(l.Id)).ToListAsync();
        var items = listings.Zip(await ItemsAsync(db, dd, listings)).ToDictionary(x => x.First.Id, x => x.Second);
        return reports.Select(r => (object)new
        {
            r.Id, r.Reason, r.Count, Notes = MapReportIntake.NotesOf(r.Notes), r.CreatedAt, r.LastReportedAt, Listing = items.GetValueOrDefault(r.TargetId),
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
