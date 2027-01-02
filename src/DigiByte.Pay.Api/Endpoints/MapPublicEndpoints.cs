using System.Globalization;
using System.Text.Json;
using DigiByte.Pay.Api.Auth;
using DigiByte.Pay.Api.Data;
using DigiByte.Pay.Api.Services;
using DigiByte.Pay.Api.Services.Map;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace DigiByte.Pay.Api.Endpoints;

/// <summary>
/// The merchant map as anyone may see it (specs/048 contracts/api.md). While it is closed, everything that tells what is
/// on it answers 404, except to an operator; its status, the town search and new suggestions still work. Answers hold only what a listing publishes, so nothing here may read a listing's private fields.
/// </summary>
public static class MapPublicEndpoints
{
    public const string ReadLimit = "map-read";
    public const string SearchLimit = "map-search";
    public const string PictureLimit = "map-picture";

    public static RouteGroupBuilder MapMapPublicEndpoints(this RouteGroupBuilder group)
    {
        group.MapGet("/status", async (DigiPayDbContext db, CancellationToken ct) => Results.Ok(new { open = await MapVisibility.IsOpenAsync(db, ct) }))
            .RequireRateLimiting(ReadLimit);

        group.MapGet("/listings", async (HttpContext ctx, DigiPayDbContext db, OperatorGate gate, DdSurfacesGate dd, MapSnapshot snapshot, CancellationToken ct) =>
        {
            var access = await AccessAsync(ctx.Request, db, gate, ct);
            if (access is Access.None) return Closed();
            var list = access is Access.Operator ? await snapshot.BuildAsync(db, dd, asOperator: true, ct) : await snapshot.GetAsync(ct);
            ctx.Response.Headers.ETag = list.ETag;
            return ctx.Request.Headers.IfNoneMatch == list.ETag ? Results.StatusCode(StatusCodes.Status304NotModified) : Results.Bytes(list.Json, "application/json");
        }).RequireRateLimiting(ReadLimit);

        group.MapGet("/listings/{id}", async (string id, HttpContext ctx, DigiPayDbContext db, OperatorGate gate, DdSurfacesGate dd, MapSnapshot snapshot, CancellationToken ct) =>
        {
            var access = await AccessAsync(ctx.Request, db, gate, ct);
            if (access is Access.None) return Closed();
            var listing = await MapVisibility.Listings(db, access is Access.Operator).FirstOrDefaultAsync(l => l.Id == id && l.PublicLat != null && l.PublicLon != null, ct);
            var store = listing is null ? null : await db.Stores.AsNoTracking().FirstOrDefaultAsync(s => s.Id == listing.StoreId, ct);
            if (store is null)
            {
                if (await MapVisibility.Places(db, DateTime.UtcNow, access is Access.Operator).FirstOrDefaultAsync(p => p.Id == id, ct) is not { } place)
                    return Results.NotFound(new { error = "not_found" });
                var p = snapshot.ToItem(place, (await MapPictureRules.ApprovedAsync(db, place.Id, ct)).GetValueOrDefault(place.Id));
                // No payment link: DigiPay can't take payments for it (FR-032). The proof link is for operators only.
                return Results.Ok(new { p.Id, p.Kind, p.Name, p.Cat, p.Lat, p.Lon, p.Approx, p.Cc, p.Dgb, p.Dd, p.Paid, p.New, p.Logo, p.Photo, place.Address, place.Website, place.CheckedAt });
            }
            var i = snapshot.ToItem(listing!, store, dd, (await MapPictureRules.ApprovedAsync(db, listing!.Id, ct)).GetValueOrDefault(listing.Id));
            return Results.Ok(new
            {
                i.Id, i.Kind, i.Name, i.Cat, i.Lat, i.Lon, i.Approx, i.Cc, i.Dgb, i.Dd, i.Paid, i.New, i.Hours, i.Tz, i.Logo, i.Photo,
                Address = listing!.PublicAddress, listing.Description, listing.Website, listing.Phone,
                PayUrl = StorefrontCheckoutService.IsAvailable(store) ? $"/pay/store/{Uri.EscapeDataString(store.Id)}" : null,
            });
        }).RequireRateLimiting(ReadLimit);

        // Only an approved picture of a listing or community place that is public right now, so hiding that hides its pictures too.
        group.MapGet("/pictures/{id}", async (string id, HttpContext ctx, DigiPayDbContext db, OperatorGate gate, CancellationToken ct) =>
        {
            var access = await AccessAsync(ctx.Request, db, gate, ct);
            if (access is Access.None) return Closed();
            var listings = MapVisibility.Listings(db, access is Access.Operator);
            var places = MapVisibility.Places(db, DateTime.UtcNow, access is Access.Operator);
            var found = db.MapPictures.AsNoTracking().Where(p => p.Id == id && p.ApprovedAt != null && listings.Any(l => l.Id == p.ListingId)).Select(p => p.Jpeg)
                .Concat(db.MapPlacePictures.AsNoTracking().Where(p => p.Id == id && places.Any(l => l.Id == p.PlaceId)).Select(p => p.Jpeg));
            var etag = $"\"{id}\"";
            if (ctx.Request.Headers.IfNoneMatch == etag && await found.AnyAsync(ct)) return Results.StatusCode(StatusCodes.Status304NotModified);
            if (await found.FirstOrDefaultAsync(ct) is not { } jpeg) return Results.NotFound(new { error = "not_found" });
            ctx.Response.Headers.ETag = etag;
            ctx.Response.Headers.XContentTypeOptions = "nosniff";
            return Results.Bytes(jpeg, "image/jpeg");
        }).RequireRateLimiting(PictureLimit);

        // DigiPay's own list of towns; what is typed goes nowhere else and isn't logged. It says nothing about the map, and "Add your
        // business" needs it while the map is closed.
        group.MapGet("/places", (string? q, PlaceIndex places) =>
        {
            if (!PlaceIndex.IsValidQuery(q)) return Results.BadRequest(new { error = "invalid_field", field = "q" });
            return Results.Ok(places.Search(q!).Select(p => new { p.Name, p.Region, cc = p.Country, p.Lat, p.Lon, tz = p.TimeZone }));
        }).RequireRateLimiting(SearchLimit);

        // Anonymous, as constitution 1.4.0 allows: it only adds to what operators look at and never hides anything (FR-025).
        group.MapPost("/reports", async (HttpContext ctx, DigiPayDbContext db, OperatorGate gate, MapReportIntake reports, CancellationToken ct) =>
        {
            var access = await AccessAsync(ctx.Request, db, gate, ct);
            if (access is Access.None) return Closed();
            var body = await ReadAsync<ReportRequest>(ctx.Request, ct);
            if (body?.TargetId is not { Length: > 0 and <= 32 } id) return Invalid("targetId");
            if (body.Reason is not { } reason || !MapReportReason.All.Contains(reason)) return Invalid("reason");
            var note = MapListingRules.Reason(body.Note);
            if (note is null && !string.IsNullOrWhiteSpace(body.Note)) return Invalid("note");

            var asOperator = access is Access.Operator;
            if (!await MapVisibility.Listings(db, asOperator).AnyAsync(l => l.Id == id && l.PublicLat != null && l.PublicLon != null, ct)
                && !await MapVisibility.Places(db, DateTime.UtcNow, asOperator).AnyAsync(p => p.Id == id, ct))
                return Results.NotFound(new { error = "not_found" });

            var (result, retryAfter) = await reports.AddAsync(TrustedClient.AddressOf(ctx), id, reason, note, ct);
            return result switch
            {
                MapReportResult.TooMany => TooMany(ctx, retryAfter),
                MapReportResult.QueueFull => QueueFull(),
                _ => Results.StatusCode(StatusCodes.Status201Created),
            };
        }).RequireRateLimiting(ReadLimit).WithMetadata(new RequestSizeLimitAttribute(8192));

        // Anonymous too, and not public until an operator approves it (FR-024, FR-030). DigiPay never opens the links in it.
        // Also taken while the map is closed, so that it can be filled before it opens (FR-041).
        group.MapPost("/suggestions", async (HttpContext ctx, DigiPayDbContext db, OperatorGate gate, PlaceIndex places, MapSuggestionIntake suggestions, CancellationToken ct) =>
        {
            var access = await AccessAsync(ctx.Request, db, gate, ct);
            if (await ReadAsync<MapSuggestionInput>(ctx.Request, ct) is not { } body) return Invalid("name");
            var (place, field) = MapSuggestionIntake.Check(body, places);
            if (place is null)
                return field == "proofUrl" && string.IsNullOrWhiteSpace(body.ProofUrl) ? Results.BadRequest(new { error = "proof_required", field }) : Invalid(field!);
            var (pictures, wrong) = MapSuggestionIntake.CheckPictures(body, place.Id);
            if (wrong is not null) return Invalid(wrong);

            // On a closed map the question itself would tell what is on it; operators are shown similar places anyway.
            if (!body.SameAsChecked && access is not Access.None)
            {
                // Only what is public, or the question itself would tell what is waiting, hidden or removed.
                var known = await PlaceMatcher.PublicAsync(db, DateTime.UtcNow, access is Access.Operator, place.TownLat, PlaceMatcher.TownKm, ct);
                if (PlaceMatcher.Similar(known, place.Name, place.TownLat, place.TownLon, PlaceMatcher.TownKm) is [var same, ..])
                    return Results.Conflict(new { error = "maybe_same", match = new { same.Id, same.Kind, same.Name, same.Cat, same.Address, same.Cc } });
            }
            var (result, retryAfter) = await suggestions.AddAsync(TrustedClient.AddressOf(ctx), place, pictures, ct);
            return result switch
            {
                MapSuggestionResult.TooMany => TooMany(ctx, retryAfter),
                MapSuggestionResult.QueueFull => QueueFull(),
                _ => Results.StatusCode(StatusCodes.Status201Created),
            };
        }).RequireRateLimiting(ReadLimit).WithMetadata(new RequestSizeLimitAttribute(MapSuggestionIntake.MaxRequest));
        return group;
    }

    private sealed record ReportRequest(string? TargetId, string? Reason, string? Note);

    private static async Task<T?> ReadAsync<T>(HttpRequest http, CancellationToken ct) where T : class
    {
        try { return await http.ReadFromJsonAsync<T>(ct); }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or BadHttpRequestException) { return null; }
    }

    private static IResult TooMany(HttpContext ctx, TimeSpan retryAfter)
    {
        ctx.Response.Headers.RetryAfter = ((int)Math.Ceiling(retryAfter.TotalSeconds)).ToString(CultureInfo.InvariantCulture);
        return Results.Json(new { error = "too_many_requests" }, statusCode: StatusCodes.Status429TooManyRequests);
    }

    private static IResult QueueFull() => Results.Json(new { error = "queue_full" }, statusCode: StatusCodes.Status503ServiceUnavailable);

    private static IResult Invalid(string field) => Results.BadRequest(new { error = "invalid_field", field });

    private enum Access { None, Public, Operator }

    private static async Task<Access> AccessAsync(HttpRequest http, DigiPayDbContext db, OperatorGate gate, CancellationToken ct) =>
        await MapVisibility.IsOpenAsync(db, ct) ? Access.Public
        : await gate.GetOperatorAsync(http, db) is not null ? Access.Operator
        : Access.None;

    private static IResult Closed() => Results.NotFound(new { error = "map_closed" });
}
