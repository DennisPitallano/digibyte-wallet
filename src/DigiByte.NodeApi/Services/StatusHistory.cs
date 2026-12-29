using System.Text.Json;

namespace DigiByte.NodeApi.Services;

/// <summary>One reading of the last day: when, and the figures the status page draws as small lines. Null when that figure was missing.</summary>
public sealed record StatusPoint(DateTimeOffset At, int? Peers, int? Mempool, decimal? PriceUsd);

/// <summary>
/// The last day of the status page's reading, one point every <see cref="Every"/>. The same public figures as
/// <c>GET /api/status</c>, nothing about visitors. Kept in a small JSON file too, so a restart doesn't lose the day; a
/// missing or unreadable file is no history.
/// </summary>
public sealed class StatusHistory
{
    public static readonly TimeSpan Every = TimeSpan.FromMinutes(5);
    public static readonly TimeSpan Keep = TimeSpan.FromHours(24);

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly object _gate = new();
    private readonly List<StatusPoint> _points = [];
    private readonly string? _path;
    private readonly ILogger<StatusHistory>? _logger;

    public StatusHistory(string? path = null, ILogger<StatusHistory>? logger = null)
    {
        _path = path;
        _logger = logger;
        if (path is null || !File.Exists(path)) return;
        try
        {
            _points.AddRange((JsonSerializer.Deserialize<List<StatusPoint>>(File.ReadAllText(path), Json) ?? []).OfType<StatusPoint>().OrderBy(p => p.At));
        }
        catch (Exception ex)
        {
            logger?.LogWarning(ex, "Could not read the status history; starting without one.");
        }
    }

    /// <summary>The points of the day before <paramref name="now"/>, oldest first.</summary>
    public IReadOnlyList<StatusPoint> Points(DateTimeOffset now)
    {
        lock (_gate) return _points.Where(p => p.At > now - Keep && p.At <= now).ToList();
    }

    /// <summary>Adds a reading taken while the node was up. One that is no news (the same reading again) or has no figures is left out.</summary>
    public void Add(NodeStatusSnapshot s)
    {
        if (s.State is not (NodeStatusSnapshot.Ok or NodeStatusSnapshot.Syncing)) return;
        // A price the page itself would call old isn't today's price.
        var price = s.DigiDollar is { OracleStale: not true, OraclePriceUsd: { Available: true, Value: { } usd } } ? usd : (decimal?)null;
        var point = new StatusPoint(s.TakenAt, s.Peers, s.MempoolTxCount.Available ? s.MempoolTxCount.Value : null, price);
        string json;
        lock (_gate)
        {
            if (_points.Count > 0 && point.At <= _points[^1].At) return;
            _points.Add(point);
            _points.RemoveAll(p => p.At <= point.At - Keep);
            if (_path is null) return;
            json = JsonSerializer.Serialize(_points, Json);
        }
        try
        {
            if (Path.GetDirectoryName(Path.GetFullPath(_path)) is { } dir) Directory.CreateDirectory(dir);
            File.WriteAllText(_path + ".tmp", json);
            File.Move(_path + ".tmp", _path, overwrite: true);
        }
        catch (Exception ex)
        {
            _logger?.LogWarning(ex, "Could not save the status history.");
        }
    }
}

/// <summary>Takes a point every <see cref="StatusHistory.Every"/>, from the same shared reading the page uses.</summary>
public sealed class StatusHistoryRecorder(StatusHistory history, NodeStatusService status, TimeProvider clock, ILogger<StatusHistoryRecorder> logger) : BackgroundService
{
    /// <summary>Lets the app start before it asks the node.</summary>
    public static readonly TimeSpan FirstAfter = TimeSpan.FromSeconds(30);

    protected override async Task ExecuteAsync(CancellationToken stop)
    {
        try
        {
            await Task.Delay(FirstAfter, clock, stop);
            while (true)
            {
                try { history.Add(await status.GetAsync()); }
                catch (Exception ex) when (ex is not OperationCanceledException) { logger.LogWarning(ex, "Could not take a status point."); }
                await Task.Delay(StatusHistory.Every, clock, stop);
            }
        }
        catch (OperationCanceledException) { /* stopping */ }
    }
}
