using System.Globalization;
using System.Text.Json;

namespace DigiByte.NodeApi.Services;

/// <summary>Mempool detail, from <c>getmempoolinfo</c>. Fees in DGB; the minimum fee is per kB.</summary>
public sealed record MempoolDetail(
    long? Bytes,
    long? UsageBytes,
    long? MaxBytes,
    decimal? TotalFeeDgb,
    decimal? MinFeeDgbPerKb);

/// <summary>Network detail, from <c>getnetworkinfo</c>, <c>getnettotals</c> and <c>uptime</c>. No addresses.</summary>
public sealed record NetworkDetail(
    int? PeersIn,
    int? PeersOut,
    int? ProtocolVersion,
    IReadOnlyList<string> Reachable,
    long? BytesReceived,
    long? BytesSent,
    long? UptimeSeconds,
    string? Warnings);

/// <summary>Chain detail: totals from <c>getchaintxstats</c>, the newest block from its header.</summary>
public sealed record ChainDetail(
    long? TxCount,
    decimal? TxPerSecond,
    string? TipAlgo,
    int? TipTxs);

/// <summary>One of DigiByte's mining algorithms, from <c>getmininginfo</c>.</summary>
public sealed record AlgoDetail(string Name, decimal? Difficulty, double? HashesPerSecond);

/// <summary>A recent block: height, hash, the algorithm that mined it, its transactions and time (unix seconds).</summary>
public sealed record BlockBrief(int Height, string? Hash, string? Algo, int? Txs, long? Time);

/// <summary>The node detail part of the status page (specs/038). Each part is null when its call failed.</summary>
public sealed record NodeDetails(
    MempoolDetail? Mempool,
    NetworkDetail? Network,
    ChainDetail? Chain,
    IReadOnlyList<AlgoDetail>? Algorithms,
    IReadOnlyList<BlockBrief>? RecentBlocks);

/// <summary>Reads node RPC answers into <see cref="NodeDetails"/> parts. Tolerant: odd or missing fields give null.</summary>
public static class NodeDetailsReader
{
    /// <summary>DigiByte's five algorithms in their usual order.</summary>
    public static readonly string[] Algorithms = ["sha256d", "scrypt", "skein", "qubit", "odo"];

    public static MempoolDetail? ReadMempool(JsonElement info) => info.ValueKind != JsonValueKind.Object ? null : new(
        Bytes: Long(info, "bytes"),
        UsageBytes: Long(info, "usage"),
        MaxBytes: Long(info, "maxmempool"),
        TotalFeeDgb: Dec(info, "total_fee"),
        MinFeeDgbPerKb: Dec(info, "mempoolminfee"));

    public static NetworkDetail? ReadNetwork(JsonElement info, JsonElement totals, JsonElement uptime)
    {
        var hasInfo = info.ValueKind == JsonValueKind.Object;
        var hasTotals = totals.ValueKind == JsonValueKind.Object;
        long? up = uptime.ValueKind == JsonValueKind.Number && uptime.TryGetInt64(out var u) && u >= 0 ? u : null;
        if (!hasInfo && !hasTotals && up is null) return null;

        var reachable = new List<string>();
        if (hasInfo && info.TryGetProperty("networks", out var nets) && nets.ValueKind == JsonValueKind.Array)
            foreach (var n in nets.EnumerateArray())
                if (Bool(n, "reachable") is true && Str(n, "name") is { } name)
                    reachable.Add(name);

        return new NetworkDetail(
            PeersIn: Int(info, "connections_in"),
            PeersOut: Int(info, "connections_out"),
            ProtocolVersion: Int(info, "protocolversion"),
            Reachable: reachable,
            BytesReceived: Long(totals, "totalbytesrecv"),
            BytesSent: Long(totals, "totalbytessent"),
            UptimeSeconds: up,
            Warnings: Str(info, "warnings"));
    }

    public static ChainDetail? ReadChain(JsonElement txStats, JsonElement tipHeader)
    {
        if (txStats.ValueKind != JsonValueKind.Object && tipHeader.ValueKind != JsonValueKind.Object) return null;
        return new ChainDetail(
            TxCount: Long(txStats, "txcount"),
            TxPerSecond: Dec(txStats, "txrate"),
            TipAlgo: Str(tipHeader, "pow_algo"),
            TipTxs: Int(tipHeader, "nTx"));
    }

    public static IReadOnlyList<AlgoDetail>? ReadAlgorithms(JsonElement mining)
    {
        if (mining.ValueKind != JsonValueKind.Object) return null;
        mining.TryGetProperty("difficulties", out var diffs);
        mining.TryGetProperty("networkhashesps", out var rates);
        if (diffs.ValueKind != JsonValueKind.Object && rates.ValueKind != JsonValueKind.Object) return null;

        var names = new List<string>(Algorithms);
        foreach (var source in new[] { diffs, rates })
            if (source.ValueKind == JsonValueKind.Object)
                foreach (var p in source.EnumerateObject())
                    if (!names.Contains(p.Name)) names.Add(p.Name);

        var list = new List<AlgoDetail>();
        foreach (var name in names)
        {
            var d = Dec(diffs, name);
            double? r = rates.ValueKind == JsonValueKind.Object && rates.TryGetProperty(name, out var rv)
                        && rv.ValueKind == JsonValueKind.Number && rv.TryGetDouble(out var rate) && rate >= 0 ? rate : null;
            if (d is null && r is null) continue;
            list.Add(new AlgoDetail(name, d, r));
        }
        return list;
    }

    /// <summary>A block header as a <see cref="BlockBrief"/>, or null without a height.</summary>
    public static BlockBrief? ReadBlock(JsonElement header) =>
        Int(header, "height") is { } h ? new BlockBrief(h, Str(header, "hash"), Str(header, "pow_algo"), Int(header, "nTx"), Long(header, "time")) : null;

    internal static string? Str(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String
            ? v.GetString() is { Length: > 0 } s ? s : null
            : null;

    private static bool? Bool(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind is JsonValueKind.True or JsonValueKind.False
            ? v.GetBoolean()
            : null;

    private static decimal? Dec(JsonElement e, string name)
    {
        if (e.ValueKind != JsonValueKind.Object || !e.TryGetProperty(name, out var v)) return null;
        if (v.ValueKind == JsonValueKind.Number && v.TryGetDecimal(out var d)) return d;
        if (v.ValueKind == JsonValueKind.String && decimal.TryParse(v.GetString(), NumberStyles.Number, CultureInfo.InvariantCulture, out var p)) return p;
        return null;
    }

    private static long? Long(JsonElement e, string name) =>
        Dec(e, name) is { } d && d == Math.Floor(d) && d is >= long.MinValue and <= long.MaxValue ? (long)d : null;

    private static int? Int(JsonElement e, string name) =>
        Long(e, name) is { } l and >= int.MinValue and <= int.MaxValue ? (int)l : null;
}
