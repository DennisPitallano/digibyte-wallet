namespace DigiByte.NodeApi.Middleware;

/// <summary>
/// Security headers for the status page, the vaults page and the test console (specs/038, research R8): everything from this address
/// only, no framing, no referrer. API responses keep their own headers (FR-020), so this only touches the page
/// paths: <c>/</c>, <c>/index.html</c>, <c>/console</c>, <c>/console.html</c>, <c>/vaults</c>,
/// <c>/vaults.html</c>, <c>/404.html</c>, <c>/favicon.ico</c>, one vault's page <c>/vaults/{mintTxid}/{vout}</c> and <c>/assets/*</c>.
/// </summary>
public class PageSecurityHeaders
{
    public const string ContentSecurityPolicy =
        "default-src 'self'; script-src 'self'; style-src 'self'; img-src 'self' data:; connect-src 'self'; " +
        "frame-ancestors 'none'; base-uri 'none'; form-action 'none'";

    /// <summary>One vault's page, <c>vaults/{mintTxid}/{vout}</c> (no leading slash, as the rewriter matches it).</summary>
    public const string VaultPagePattern = "^vaults/[0-9a-fA-F]{64}/[0-9]{1,6}/?$";

    private static readonly System.Text.RegularExpressions.Regex VaultPage = new(VaultPagePattern);

    private readonly RequestDelegate _next;

    public PageSecurityHeaders(RequestDelegate next) => _next = next;

    public static bool IsPagePath(PathString path)
    {
        var p = path.Value ?? "";
        return p is "/" or "/index.html" or "/console" or "/console/" or "/console.html"
            or "/vaults" or "/vaults/" or "/vaults.html" or "/404.html" or "/favicon.ico"
            || p.StartsWith("/assets/", StringComparison.OrdinalIgnoreCase)
            || (p.Length > 1 && VaultPage.IsMatch(p[1..]));
    }

    public static void Apply(IHeaderDictionary headers)
    {
        headers.ContentSecurityPolicy = ContentSecurityPolicy;
        headers.XContentTypeOptions = "nosniff";
        headers["Referrer-Policy"] = "no-referrer";
        // Revalidate every load (cheap with the ETag) so a deploy never leaves visitors on old scripts.
        if (string.IsNullOrEmpty(headers.CacheControl)) headers.CacheControl = "no-cache";
    }

    public Task InvokeAsync(HttpContext context)
    {
        if (IsPagePath(context.Request.Path))
        {
            context.Response.OnStarting(() =>
            {
                Apply(context.Response.Headers);
                return Task.CompletedTask;
            });
        }
        return _next(context);
    }
}
