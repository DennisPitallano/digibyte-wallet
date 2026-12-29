namespace DigiByte.NodeApi.Middleware;

/// <summary>
/// What NodeApi sends compressed: the pages with their styles and scripts, the API description, and the public readings the
/// pages poll. Nothing that answers with a key: an answer holding both a secret and a caller's text shouldn't be compressed,
/// since its length would give the secret away (BREACH).
/// </summary>
public static class CompressedPaths
{
    public static readonly string[] MimeTypes =
        ["text/html", "text/css", "text/javascript", "application/javascript", "application/json", "image/svg+xml"];

    public static bool Match(PathString path) =>
        PageSecurityHeaders.IsPagePath(path)
        || path.StartsWithSegments("/openapi")
        || path.StartsWithSegments("/api/status")
        || path.StartsWithSegments("/api/digidollar/vaults");
}
