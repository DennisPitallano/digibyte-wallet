using System.Text.Json.Serialization;

namespace DigiByte.NodeApi.Services;

/// <summary>
/// One figure on the status page. <see cref="Available"/> is false when that one call failed while the node itself
/// answered (specs/038, FR-002a), or when the node is unreachable.
/// </summary>
public sealed record Figure<T>(T? Value, bool Available) where T : struct
{
    public static Figure<T> Of(T value) => new(value, true);
    public static Figure<T> Missing { get; } = new(null, false);
}

/// <summary>DigiDollar part of the status page. When <see cref="Enabled"/> is false the other fields are null and omitted.</summary>
public sealed record DdStatus(
    bool Enabled,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? DeploymentActive = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? IndexBehind = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Figure<decimal>? OraclePriceUsd = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] long? OracleAgeSeconds = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? OracleStale = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] DdSystem? System = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] DdProtection? Protection = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] DdOracles? Oracles = null)
{
    public static DdStatus Off { get; } = new(false);
}

/// <summary>
/// The shared reading behind <c>GET /api/status</c> (specs/038, data-model.md, contracts/status-endpoint.md).
/// Contains no wallet name, fee reserve, peer addresses, host names, paths or keys (FR-005).
/// </summary>
public sealed record NodeStatusSnapshot(
    string State,
    string Network,
    string? NodeVersion,
    string? RecommendedVersion,
    bool VersionOk,
    int? Blocks,
    int? Headers,
    int? Lag,
    decimal? SyncProgress,
    int? Peers,
    bool Txindex,
    Figure<long> LastBlockAgeSeconds,
    Figure<int> MempoolTxCount,
    Figure<long> SizeOnDiskBytes,
    bool? Pruned,
    DdStatus DigiDollar,
    string Build,
    DateTimeOffset TakenAt,
    bool Refreshing,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] NodeDetails? Details = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] NodeStartup? Startup = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] NodeStatusSnapshot? LastGood = null,
    // Block the transaction index has reached; omitted when the node doesn't report it.
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? TxindexHeight = null)
{
    public const string Ok = "ok";
    public const string Syncing = "syncing";
    public const string Starting = "starting";
    public const string Unreachable = "unreachable";

    /// <summary>503 only when the node can't be reached; the body still has the full shape.</summary>
    public int HttpStatus => State == Unreachable ? StatusCodes.Status503ServiceUnavailable : StatusCodes.Status200OK;
}

/// <summary>
/// What a starting node is doing. <see cref="Step"/> is the node's own text (null when it gave none); <see cref="Done"/> and
/// <see cref="Total"/> are read from an "X of Y" step, or <see cref="Total"/> 100 from "N%". <see cref="Since"/> is the first
/// reading this service saw the node starting (after both restart, the node may have started a little earlier).
/// </summary>
public sealed record NodeStartup(
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Step,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] long? Done,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] long? Total,
    DateTimeOffset Since)
{
    public static NodeStartup From(string? step, DateTimeOffset since)
    {
        if (step is null) return new(null, null, null, since);
        var of = System.Text.RegularExpressions.Regex.Match(step, @"(\d[\d,]*)\s+of\s+(\d[\d,]*)");
        if (of.Success && long.TryParse(of.Groups[1].Value.Replace(",", ""), out var done)
            && long.TryParse(of.Groups[2].Value.Replace(",", ""), out var total) && total > 0)
            return new(step, Math.Min(done, total), total, since);
        var pct = System.Text.RegularExpressions.Regex.Match(step, @"(\d{1,3})\s*%");
        if (pct.Success && int.TryParse(pct.Groups[1].Value, out var p) && p <= 100)
            return new(step, p, 100, since);
        return new(step, null, null, since);
    }
}
