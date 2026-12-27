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
/// The merchant map as anyone may see it (specs/048 contracts/api.md). While it is closed, everything but its status answers 404,
/// except to an operator. Answers hold only what a listing publishes, so nothing here may read a listing's private fields.
/// </summary>
public static class MapPublicEndpoints
{
    public const string ReadLimit = "map-read";
    public const string SearchLimit = "map-search";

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
            if (store is null) return Results.NotFound(new { error = "not_found" });
            var i = snapshot.ToItem(listing!, store, dd);
            return Results.Ok(new
            {
                i.Id, i.Kind, i.Name, i.Cat, i.Lat, i.Lon, i.Approx, i.Cc, i.Dgb, i.Dd, i.Paid, i.New, i.Hours, i.Tz,
                Address = listing!.PublicAddress, listing.Description, listing.Website, listing.Phone,
                PayUrl = StorefrontCheckoutService.IsAvailable(store) ? $"/pay/store/{Uri.EscapeDataString(store.Id)}" : null,
            });
        }).RequireRateLimiting(ReadLimit);

        // DigiPay's own list of towns; what is typed goes nowhere else and isn't logged.
        group.MapGet("/places", async (string? q, HttpRequest http, DigiPayDbContext db, OperatorGate gate, PlaceIndex places, CancellationToken ct) =>
        {
            if (await AccessAsync(http, db, gate, ct) is Access.None) return Closed();
            if (!PlaceIndex.IsValidQuery(q)) return Results.BadRequest(new { error = "invalid_field", field = "q" });
            return Results.Ok(places.Search(q!).Select(p => new { p.Name, p.Region, cc = p.Country, p.Lat, p.Lon, tz = p.TimeZone }));
        }).RequireRateLimiting(SearchLimit);

        // Anonymous, as constitution 1.4.0 allows: it only adds to what operators look at and never hides anything (FR-025).
        group.MapPost("/reports", async (HttpContext ctx, DigiPayDbContext db, OperatorGate gate, MapReportIntake reports, CancellationToken ct) =>
        {
            var access = await AccessAsync(ctx.Request, db, gate, ct);
            if (access is Access.None) return Closed();
            ReportRequest? body;
            try { body = await ctx.Request.ReadFromJsonAsync<ReportRequest>(ct); }
            catch (Exception ex) when (ex is JsonException or InvalidOperationException or BadHttpRequestException) { body = null; }
            if (body?.TargetId is not { Length: > 0 and <= 32 } id) return Invalid("targetId");
            if (body.Reason is not { } reason || !MapReportReason.All.Contains(reason)) return Invalid("reason");
            var note = MapListingRules.Reason(body.Note);
            if (note is null && !string.IsNullOrWhiteSpace(body.Note)) return Invalid("note");

            var asOperator = access is Access.Operator;
            if (!await MapVisibility.Listings(db, asOperator).AnyAsync(l => l.Id == id && l.PublicLat != null && l.PublicLon != null, ct)
                && !await MapVisibility.Places(db, DateTime.UtcNow, asOperator).AnyAsync(p => p.Id == id, ct))
                return Results.NotFound(new { error = "not_found" });

            var (result, retryAfter) = await reports.AddAsync(TrustedClient.AddressOf(ctx), id, reason, note, ct);
            if (result is MapReportResult.TooMany)
            {
                ctx.Response.Headers.RetryAfter = ((int)Math.Ceiling(retryAfter.TotalSeconds)).ToString(CultureInfo.InvariantCulture);
                return Results.Json(new { error = "too_many_requests" }, statusCode: StatusCodes.Status429TooManyRequests);
            }
            return result is MapReportResult.QueueFull
                ? Results.Json(new { error = "queue_full" }, statusCode: StatusCodes.Status503ServiceUnavailable)
                : Results.StatusCode(StatusCodes.Status201Created);
        }).RequireRateLimiting(ReadLimit).WithMetadata(new RequestSizeLimitAttribute(8192));
        return group;
    }

    private sealed record ReportRequest(string? TargetId, string? Reason, string? Note);

    private static IResult Invalid(string field) => Results.BadRequest(new { error = "invalid_field", field });

    private enum Access { None, Public, Operator }

    private static async Task<Access> AccessAsync(HttpRequest http, DigiPayDbContext db, OperatorGate gate, CancellationToken ct) =>
        await MapVisibility.IsOpenAsync(db, ct) ? Access.Public
        : await gate.GetOperatorAsync(http, db) is not null ? Access.Operator
        : Access.None;

    private static IResult Closed() => Results.NotFound(new { error = "map_closed" });
}
