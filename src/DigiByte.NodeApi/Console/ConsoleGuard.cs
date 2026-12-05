using DigiByte.NodeApi.Metrics;

namespace DigiByte.NodeApi.Console;

/// <summary>The console's own rate-limit window, kept apart from the usage counters' limiter.</summary>
public sealed record ConsoleRateLimiter(MetricsRateLimiter Limiter);

/// <summary>
/// Rules for requests sent from the test console (specs/038, contracts/console-guard.md). Acts only on requests
/// that carry <c>X-NodeApi-Console</c>; every other request passes untouched, so the wallet and DigiPay are never
/// affected (FR-020, SC-009).
/// <list type="number">
/// <item>G1: more than <see cref="RequestsPerMinute"/> console requests a minute from one visitor → 429 with
/// <c>Retry-After</c>. Refused requests count too.</item>
/// <item>G2: a route that changes anything, or isn't classified → 403, even with a valid operator key (FR-016).</item>
/// <item>G3: otherwise the request goes on, and the existing key gates apply exactly as before (FR-015).</item>
/// </list>
/// Runs before <see cref="Middleware.WriteKeyAuthMiddleware"/> and <see cref="Middleware.OperatorRouteGate"/>.
/// </summary>
public class ConsoleGuard
{
    public const string HeaderName = "X-NodeApi-Console";
    public const int RequestsPerMinute = 30;

    private readonly RequestDelegate _next;
    private readonly ConsoleRateLimiter _limiter;
    private readonly TimeProvider _clock;

    public ConsoleGuard(RequestDelegate next, ConsoleRateLimiter limiter, TimeProvider clock)
    {
        _next = next;
        _limiter = limiter;
        _clock = clock;
    }

    public async Task InvokeAsync(HttpContext context)
    {
        if (!context.Request.Headers.ContainsKey(HeaderName) || HttpMethods.IsOptions(context.Request.Method))
        {
            await _next(context);
            return;
        }

        var now = _clock.GetUtcNow();
        if (!_limiter.Limiter.Allow(context.Connection.RemoteIpAddress, now))
        {
            var retryAfter = Math.Max(1, (int)Math.Ceiling(_limiter.Limiter.RetryAfter(context.Connection.RemoteIpAddress, now).TotalSeconds));
            context.Response.StatusCode = StatusCodes.Status429TooManyRequests;
            context.Response.Headers.RetryAfter = retryAfter.ToString(System.Globalization.CultureInfo.InvariantCulture);
            await context.Response.WriteAsJsonAsync(new { error = "console rate limit", retryAfterSeconds = retryAfter });
            return;
        }

        if (EffectOf(context) != RouteEffect.Read)
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            await context.Response.WriteAsJsonAsync(new { error = "read-only console" });
            return;
        }

        await _next(context);
    }

    /// <summary>The effect of the route this request matched; no match, or an unclassified route, counts as a change.</summary>
    private static RouteEffect EffectOf(HttpContext context)
    {
        if (context.GetEndpoint() is not RouteEndpoint endpoint) return RouteEffect.Change;
        return ConsoleRouteCatalog.EffectOf(context.Request.Method, endpoint.RoutePattern.RawText);
    }
}
