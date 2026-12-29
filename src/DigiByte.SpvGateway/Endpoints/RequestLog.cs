namespace DigiByte.SpvGateway.Endpoints;

/// <summary>One request the gateway answered: when, which kind of call, how it ended and how long it took. Nothing that identifies a wallet.</summary>
/// <param name="Test">True for a request the operator sent from the status page (it carries <c>X-Test-Request</c>), so it is not mistaken for a wallet.</param>
public sealed record RequestEntry(DateTimeOffset At, string Method, string Route, int Status, int Ms, bool Test = false);

/// <summary>What the gateway answered since it started or the list was cleared. A request sent from the status page counts in the totals only.</summary>
/// <param name="WalletCalls">Everything asked for except health checks.</param>
/// <param name="HealthChecks">Requests for the health report: monitors all day, and wallets that look whether the gateway is there.</param>
/// <param name="LastWalletCallAt">When the last of the wallet calls came in, or null.</param>
public sealed record RequestSummary(long Total, long Errors, long WalletCalls, long HealthChecks, DateTimeOffset? LastWalletCallAt,
    IReadOnlyDictionary<string, long> ByRoute, IReadOnlyList<RequestEntry> Recent);

/// <summary>
/// The last few requests the gateway answered, kept in memory only, so an operator can see that wallets are reaching it. It records the
/// route pattern (such as <c>/v1/tx/{txid}</c>, never the value in it), the status and the time taken: no query string, no body, no
/// addresses, no transaction ids and nothing about who asked. It is lost on restart.
/// </summary>
public sealed class RequestLog(int capacity = 40)
{
    private readonly object _gate = new();
    private readonly Queue<RequestEntry> _recent = new();
    private readonly Dictionary<string, long> _byRoute = [];
    private long _total;
    private long _errors;
    private long _walletCalls;
    private long _healthChecks;
    private DateTimeOffset? _lastWalletCallAt;

    public void Record(RequestEntry entry)
    {
        lock (_gate)
        {
            _total++;
            if (entry.Status >= 400)
                _errors++;
            if (entry.Route == "/v1/health")
                _healthChecks += entry.Test ? 0 : 1;
            else if (!entry.Test)
            {
                _walletCalls++;
                _lastWalletCallAt = entry.At;
            }
            var key = $"{entry.Method} {entry.Route}";
            _byRoute[key] = _byRoute.GetValueOrDefault(key) + 1;
            _recent.Enqueue(entry);
            while (_recent.Count > capacity)
                _recent.Dequeue();
        }
    }

    /// <summary>Forgets every request and starts the totals again from zero.</summary>
    public void Clear()
    {
        lock (_gate)
        {
            _recent.Clear();
            _byRoute.Clear();
            _total = 0;
            _errors = 0;
            _walletCalls = 0;
            _healthChecks = 0;
            _lastWalletCallAt = null;
        }
    }

    /// <summary>The totals and the recent requests, newest first.</summary>
    public RequestSummary Snapshot()
    {
        lock (_gate)
            return new(_total, _errors, _walletCalls, _healthChecks, _lastWalletCallAt, new Dictionary<string, long>(_byRoute), _recent.Reverse().ToList());
    }
}

/// <summary>
/// Records each answered request in the <see cref="RequestLog"/>. The status page's own polling (it sends <c>X-Status-Page</c>), the page
/// and its files, the operator reset, and cross-origin preflight checks are left out, so what is listed is what wallets and monitors asked for.
/// </summary>
public sealed class RequestLogMiddleware(RequestDelegate next, RequestLog log, SpvGatewayOptions options)
{
    public async Task InvokeAsync(HttpContext context)
    {
        if (!options.ShowRequestLog)
        {
            await next(context);
            return;
        }

        var started = System.Diagnostics.Stopwatch.GetTimestamp();
        try
        {
            await next(context);
        }
        finally
        {
            Record(context, started);
        }
    }

    private void Record(HttpContext context, long started)
    {
        var request = context.Request;
        if (HttpMethods.IsOptions(request.Method) || request.Headers.ContainsKey("X-Status-Page"))
            return;
        // Only requests that matched an API route are listed; the route pattern is used, so identifiers in the path never appear.
        if (context.GetEndpoint() is not RouteEndpoint endpoint || endpoint.RoutePattern.RawText is not { } route)
            return;
        if (route is "/" or "/status.json" or "/status/reset")
            return;
        log.Record(new RequestEntry(DateTimeOffset.UtcNow, request.Method, route, context.Response.StatusCode, (int)System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds, request.Headers.ContainsKey("X-Test-Request")));
    }
}
