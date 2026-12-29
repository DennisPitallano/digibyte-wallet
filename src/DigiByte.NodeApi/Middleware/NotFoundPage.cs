namespace DigiByte.NodeApi.Middleware;

/// <summary>
/// Shows <c>404.html</c> when a browser opens an address that isn't there. The status stays 404, and API addresses
/// keep their own empty or JSON answers: only a GET or HEAD that asks for HTML outside <c>/api</c> and
/// <c>/openapi</c>, and that nothing else has answered, gets the page.
/// </summary>
public class NotFoundPage
{
    private readonly RequestDelegate _next;
    private readonly IWebHostEnvironment _env;

    public NotFoundPage(RequestDelegate next, IWebHostEnvironment env) => (_next, _env) = (next, env);

    public async Task InvokeAsync(HttpContext context)
    {
        await _next(context);

        var (request, response) = (context.Request, context.Response);
        if (response.StatusCode != StatusCodes.Status404NotFound || response.HasStarted || response.ContentType is not null) return;
        if (!HttpMethods.IsGet(request.Method) && !HttpMethods.IsHead(request.Method)) return;
        if (request.Path.StartsWithSegments("/api") || request.Path.StartsWithSegments("/openapi")) return;
        if (!request.Headers.Accept.ToString().Contains("text/html", StringComparison.OrdinalIgnoreCase)) return;

        var page = _env.WebRootFileProvider.GetFileInfo("404.html");
        if (!page.Exists) return;

        PageSecurityHeaders.Apply(response.Headers);
        response.ContentType = "text/html; charset=utf-8";
        if (HttpMethods.IsHead(request.Method)) return;
        await response.SendFileAsync(page, context.RequestAborted);
    }
}
