using System.Net;
using DigiByte.Pay.Web.Components.Shared.Ui;
using Microsoft.AspNetCore.Mvc;

namespace DigiByte.Pay.Web;

/// <summary>
/// The merchant map's data for the page's script, from this site, so the visitor's browser needs no other address (specs/048
/// contracts/api.md). An operator's look at the closed map sends the sign-in token; those answers are never kept or shared.
/// </summary>
public static class MapEndpoints
{
    private const string ForAMinute = "public, max-age=60";
    /// <summary>The API's own limit (MapSuggestionIntake.MaxRequest): "Add your business" may send a logo and a photo along.</summary>
    private const int MaxSuggestion = 230_000;

    public sealed record PlacesRequest(string? Q);
    public sealed record ReportRequest(string? TargetId, string? Reason, string? Note);

    public sealed record TownRequest(string? Name, string? Cc, double? Lat, double? Lon);
    public sealed record PinRequest(double? Lat, double? Lon);
    public sealed record SuggestionRequest(string? Name, string? Category, string? Address, TownRequest? Town, bool Dgb, bool Dd, string? ProofUrl, string? Website, bool SameAsChecked, PinRequest? Pin = null, string? Logo = null, string? Photo = null);

    public static IEndpointRouteBuilder MapMapData(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/map/data").ExcludeFromDescription();

        group.MapGet("/listings", async (HttpContext ctx, MapData data, IHttpClientFactory http, IConfiguration configuration, CancellationToken ct) =>
        {
            if (HasToken(ctx)) return await PassOnAsync(ctx, http, configuration, "/listings", ct);
            var (list, status) = await data.GetListAsync(VisitorHeaders.AddressOf(ctx), ct);
            if (list is null) return Refused(ctx, status);

            var headers = ctx.Response.Headers;
            headers.CacheControl = ForAMinute;
            headers.Vary = "Accept-Encoding";
            // Weak: the same list in different compressions.
            var etag = headers.ETag = $"W/{list.ETag}";
            if (ctx.Request.Headers.IfNoneMatch == etag) return Results.StatusCode(StatusCodes.Status304NotModified);
            var accepts = ctx.Request.Headers.AcceptEncoding.ToString();
            var (body, encoding) = accepts.Contains("br", StringComparison.OrdinalIgnoreCase) ? (list.Brotli, "br")
                : accepts.Contains("gzip", StringComparison.OrdinalIgnoreCase) ? (list.Gzip, "gzip")
                : (list.Json, null);
            if (encoding is not null) headers.ContentEncoding = encoding;
            return Results.Bytes(body, "application/json");
        });

        group.MapGet("/listings/{id}", (string id, HttpContext ctx, IHttpClientFactory http, IConfiguration configuration, CancellationToken ct) =>
            // Only what an id can look like, so that no other API address can be reached through here.
            id.All(c => char.IsAsciiLetterOrDigit(c) || c == '_') ? PassOnAsync(ctx, http, configuration, $"/listings/{id}", ct) : Task.FromResult(Refused(ctx, HttpStatusCode.NotFound)));

        group.MapGet("/pictures/{id}", (string id, HttpContext ctx, IHttpClientFactory http, IConfiguration configuration, CancellationToken ct) =>
            id.All(c => char.IsAsciiLetterOrDigit(c) || c == '_') ? PictureAsync(ctx, http, configuration, id, ct) : Task.FromResult(Refused(ctx, HttpStatusCode.NotFound)));

        // POST, so that what a visitor types is in no address and therefore in no access log.
        group.MapPost("/places", async (PlacesRequest body, HttpContext ctx, IHttpClientFactory http, IConfiguration configuration, CancellationToken ct) =>
            body.Q is { Length: > 0 and <= 60 } q ? await PassOnAsync(ctx, http, configuration, $"/places?q={Uri.EscapeDataString(q)}", ct) : Refused(ctx, HttpStatusCode.BadRequest))
            .WithMetadata(new RequestSizeLimitAttribute(4096));

        // The API checks it, and counts it for this visitor.
        group.MapPost("/reports", (ReportRequest body, HttpContext ctx, IHttpClientFactory http, IConfiguration configuration, CancellationToken ct) =>
            PassOnAsync(ctx, http, configuration, "/reports", ct, body)).WithMetadata(new RequestSizeLimitAttribute(8192));
        group.MapPost("/suggestions", (SuggestionRequest body, HttpContext ctx, IHttpClientFactory http, IConfiguration configuration, CancellationToken ct) =>
            PassOnAsync(ctx, http, configuration, "/suggestions", ct, body, withReason: true)).WithMetadata(new RequestSizeLimitAttribute(MaxSuggestion));
        return app;
    }

    private static bool HasToken(HttpContext ctx) => ctx.Request.Headers.Authorization.Count > 0;

    /// <summary>A merchant's picture. Kept by browsers for 4 minutes, so that one of a hidden listing is gone within five (FR-022).</summary>
    private static async Task<IResult> PictureAsync(HttpContext ctx, IHttpClientFactory http, IConfiguration configuration, string id, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, $"{MapData.ApiPath}/pictures/{id}");
        VisitorHeaders.Add(request, configuration, VisitorHeaders.AddressOf(ctx));
        // The id names the one picture it ever stands for, so it is its own tag; the API still says whether it may be shown.
        var etag = $"\"{id}\"";
        if (ctx.Request.Headers.IfNoneMatch == etag) request.Headers.TryAddWithoutValidation("If-None-Match", etag);
        try
        {
            using var response = await http.CreateClient("PayApi").SendAsync(request, ct);
            if (!response.IsSuccessStatusCode && response.StatusCode is not HttpStatusCode.NotModified) return Refused(ctx, response.StatusCode);
            ctx.Response.Headers.CacheControl = "public, max-age=240";
            ctx.Response.Headers.ETag = etag;
            if (response.StatusCode is HttpStatusCode.NotModified) return Results.StatusCode(StatusCodes.Status304NotModified);
            // Whatever it holds, a browser may only show it as a picture.
            ctx.Response.Headers.XContentTypeOptions = "nosniff";
            ctx.Response.Headers.ContentSecurityPolicy = "default-src 'none'; sandbox";
            return Results.Bytes(await response.Content.ReadAsByteArrayAsync(ct), "image/jpeg");
        }
        catch (Exception ex) when (ex is HttpRequestException || (ex is OperationCanceledException && !ct.IsCancellationRequested))
        {
            return Refused(ctx, HttpStatusCode.BadGateway);
        }
    }

    /// <param name="withReason">Also hands on which field is wrong and which place it may be, as the API says it.</param>
    private static async Task<IResult> PassOnAsync(HttpContext ctx, IHttpClientFactory http, IConfiguration configuration, string path, CancellationToken ct, object? body = null, bool withReason = false)
    {
        using var request = new HttpRequestMessage(body is null ? HttpMethod.Get : HttpMethod.Post, MapData.ApiPath + path) { Content = body is null ? null : JsonContent.Create(body) };
        VisitorHeaders.Add(request, configuration, VisitorHeaders.AddressOf(ctx));
        if (HasToken(ctx)) request.Headers.TryAddWithoutValidation("Authorization", ctx.Request.Headers.Authorization.ToString());
        try
        {
            using var response = await http.CreateClient("PayApi").SendAsync(request, ct);
            if (withReason && response is { StatusCode: HttpStatusCode.BadRequest or HttpStatusCode.Conflict, Content.Headers.ContentType.MediaType: "application/json" })
            {
                ctx.Response.Headers.CacheControl = "no-store";
                return Results.Text(await response.Content.ReadAsStringAsync(ct), "application/json", statusCode: (int)response.StatusCode);
            }
            if (!response.IsSuccessStatusCode) return Refused(ctx, response.StatusCode);
            ctx.Response.Headers.CacheControl = HasToken(ctx) || !HttpMethods.IsGet(ctx.Request.Method) ? "no-store" : ForAMinute;
            if (response.StatusCode is HttpStatusCode.Created) return Results.StatusCode(StatusCodes.Status201Created);
            return Results.Bytes(await response.Content.ReadAsByteArrayAsync(ct), "application/json");
        }
        catch (Exception ex) when (ex is HttpRequestException || (ex is OperationCanceledException && !ct.IsCancellationRequested))
        {
            return Refused(ctx, HttpStatusCode.BadGateway);
        }
    }

    /// <summary>Says only what the page needs to know; whatever else went wrong at the API stays there.</summary>
    private static IResult Refused(HttpContext ctx, HttpStatusCode status)
    {
        ctx.Response.Headers.CacheControl = "no-store";
        return status switch
        {
            HttpStatusCode.NotFound => Results.Json(new { error = "not_found" }, statusCode: 404),
            HttpStatusCode.BadRequest => Results.Json(new { error = "invalid_field" }, statusCode: 400),
            HttpStatusCode.TooManyRequests => Results.Json(new { error = "too_many_requests" }, statusCode: 429),
            _ => Results.Json(new { error = "unavailable" }, statusCode: 502),
        };
    }
}
