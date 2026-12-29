using System.Security.Cryptography;
using System.Text;
using DigiByte.Crypto.Headers;
using DigiByte.SpvGateway.Index;
using DigiByte.SpvGateway.Sync;

namespace DigiByte.SpvGateway.Endpoints;

public static class StatusPage
{
    private static readonly Lazy<string> Html = new(LoadHtml);

    /// <summary>
    /// GET /: a page for the operator that shows the sync progress by polling /v1/health and /status.json every two seconds while it is on
    /// screen. It shows only
    /// what the gateway reports about itself (no wallet or client data exists to show), and everything it uses (fonts, the mascot images)
    /// is served by the gateway itself, so it loads nothing from another site.
    /// </summary>
    public static void MapStatusPage(this IEndpointRouteBuilder app)
    {
        app.MapGet("/", () => Results.Content(Html.Value, "text/html; charset=utf-8"));
        // Where the headers start (the built-in checkpoint) and where the block index has got to: the part of the picture /v1/health does
        // not carry, and how old the newest checked block is (its age, not its time, so a visitor's own clock being wrong changes nothing).
        // The recent requests come with it (route, status and time only; see RequestLog), unless the operator turned that off.
        app.MapGet("/status.json", (BlockIndexStore index, HeaderStore headers, RequestLog log, SpvGatewayOptions options) =>
        {
            var asked = log.Snapshot();
            return Results.Json(new
            {
                headersFromHeight = Checkpoints.Mainnet.Height,
                indexedFromHeight = index.IndexedFromHeight(),
                indexedToHeight = index.IndexedToHeight(),
                newestBlockAgeSeconds = headers.BestTip() is { } tip ? Math.Max(0, DateTimeOffset.UtcNow.ToUnixTimeSeconds() - tip.Header.Time) : (long?)null,
                requests = options.ShowRequestLog
                    ? new { asked.Total, asked.Errors, asked.WalletCalls, asked.HealthChecks, asked.LastWalletCallAt, asked.ByRoute, asked.Recent, canReset = options.AdminToken is not null }
                    : null,
            });
        });
    }

    /// <summary>
    /// POST /status/reset: clears the request list. It exists only when the operator set <c>SpvGateway:AdminToken</c> (otherwise 404), needs that
    /// token in the <c>X-Admin-Token</c> header (compared without leaking how much of it matched), and answers a wrong token slowly so guessing
    /// gets nowhere. It never touches wallet data, because there is none.
    /// </summary>
    public static void MapStatusReset(this IEndpointRouteBuilder app)
    {
        app.MapPost("/status/reset", async (HttpContext context, RequestLog log, SpvGatewayOptions options, ILoggerFactory loggers) =>
        {
            if (options.AdminToken is not { } token)
                return Results.NotFound();

            var given = context.Request.Headers["X-Admin-Token"].ToString();
            var ok = CryptographicOperations.FixedTimeEquals(SHA256.HashData(Encoding.UTF8.GetBytes(given)), SHA256.HashData(Encoding.UTF8.GetBytes(token)));
            if (!ok)
            {
                await Task.Delay(750, context.RequestAborted);
                return Results.Json(new { error = "unauthorized" }, statusCode: StatusCodes.Status401Unauthorized);
            }

            log.Clear();
            loggers.CreateLogger("StatusPage").LogWarning("The request list was reset from the status page.");
            return Results.Ok(new { cleared = true });
        });
    }

    /// <summary>
    /// Sends the page and its readings compressed. Only these two: they hold nothing secret and repeat nothing the caller sent, and what
    /// <c>/v1/*</c> answers stays exactly as it was.
    /// </summary>
    public static void UseStatusPageCompression(this WebApplication app) =>
        app.UseWhen(http => HttpMethods.IsGet(http.Request.Method) && http.Request.Path.Value is "/" or "/status.json", branch => branch.UseResponseCompression());

    private static string LoadHtml()
    {
        var assembly = typeof(StatusPage).Assembly;
        var name = assembly.GetManifestResourceNames().Single(n => n.EndsWith("status.html", StringComparison.Ordinal));
        using var stream = assembly.GetManifestResourceStream(name)!;
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
