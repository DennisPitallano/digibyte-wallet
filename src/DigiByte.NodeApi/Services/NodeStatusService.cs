using System.Text.Json;
using DigiByte.NodeApi.DigiDollar;

namespace DigiByte.NodeApi.Services;

/// <summary>Calls one RPC method with arguments and returns the raw result. Lets the status service be tested without a node.</summary>
public delegate Task<JsonElement> StatusRpcCall(string method, object?[] args);

/// <summary>
/// One shared reading of the node for the status page (specs/038, research R2, contracts/status-endpoint.md).
/// <list type="bullet">
/// <item>The node is asked at most once every <see cref="CacheFor"/> (5 s) however many people have the page open (S1).</item>
/// <item>Only one refresh runs at a time. Callers that arrive while it runs get the previous reading with <c>Refreshing = true</c>.</item>
/// <item>Each figure is fetched separately: one failing call marks only that figure unavailable (S2, FR-002a).</item>
/// <item>Answers within <see cref="TimeLimit"/> (10 s) even when the node hangs (S5); the very first caller with no
/// reading yet gets an "unreachable" reading with <c>Refreshing = true</c> if the first refresh isn't done in time (S6).</item>
/// </list>
/// </summary>
public sealed class NodeStatusService
{
    public const int DefaultOracleStaleSeconds = 1800;
    public static readonly TimeSpan CacheFor = TimeSpan.FromSeconds(5);
    public static readonly TimeSpan TimeLimit = TimeSpan.FromSeconds(10);

    private readonly StatusRpcCall _rpc;
    private readonly Func<Task<NodeHealth>> _health;
    private readonly bool _isTestnet;
    private readonly bool _ddEnabled;
    private readonly DdIndexStatus _ddIndex;
    private readonly TimeProvider _clock;
    private readonly int _oracleStaleSeconds;
    private readonly TimeSpan _callTimeout;
    private readonly TimeSpan _timeLimit;
    private readonly LastStatusStore? _store;

    // Only ReadAsync touches these, and only one read runs at a time.
    private NodeStatusSnapshot? _lastGood;
    private DateTimeOffset? _startingSince;

    private readonly object _gate = new();
    private NodeStatusSnapshot? _snapshot;
    private Task<NodeStatusSnapshot>? _refresh;

    public NodeStatusService(
        StatusRpcCall rpc,
        Func<Task<NodeHealth>> health,
        bool isTestnet,
        bool ddEnabled,
        DdIndexStatus ddIndex,
        TimeProvider clock,
        int oracleStaleSeconds = DefaultOracleStaleSeconds,
        TimeSpan? timeLimit = null,
        LastStatusStore? store = null)
    {
        _store = store;
        _lastGood = store?.Load();
        _rpc = rpc;
        _health = health;
        _isTestnet = isTestnet;
        _ddEnabled = ddEnabled;
        _ddIndex = ddIndex;
        _clock = clock;
        _oracleStaleSeconds = oracleStaleSeconds;
        _timeLimit = timeLimit ?? TimeLimit;
        // Each sub-call gets most of the budget, so one slow call can't eat the whole answer time.
        _callTimeout = _timeLimit * 0.8;
    }

    public async Task<NodeStatusSnapshot> GetAsync()
    {
        Task<NodeStatusSnapshot> refresh;
        NodeStatusSnapshot? previous;
        lock (_gate)
        {
            previous = _snapshot;
            if (previous is not null && _clock.GetUtcNow() - previous.TakenAt < CacheFor)
                return previous;

            if (_refresh is { IsCompleted: false } running)
            {
                // Someone else is already reading the node: don't ask it again.
                if (previous is not null) return previous with { Refreshing = true };
                refresh = running;
            }
            else
            {
                refresh = _refresh = RefreshAsync();
            }
        }

        var finished = await Task.WhenAny(refresh, Task.Delay(_timeLimit, _clock)) == refresh;
        if (finished) return await refresh;

        return previous is not null
            ? previous with { Refreshing = true }
            : Unreachable(_clock.GetUtcNow()) with { Refreshing = true };
    }

    private async Task<NodeStatusSnapshot> RefreshAsync()
    {
        await Task.Yield();
        var snapshot = await ReadAsync();
        lock (_gate) _snapshot = snapshot;
        return snapshot;
    }

    private async Task<NodeStatusSnapshot> ReadAsync()
    {
        var reading = await ReadNodeAsync();
        switch (reading.State)
        {
            case NodeStatusSnapshot.Starting:
                // What the node is doing, since when, and the figures from before the restart.
                _startingSince ??= reading.TakenAt;
                return reading with { Startup = NodeStartup.From(_startupStep, _startingSince.Value), LastGood = _lastGood };
            case NodeStatusSnapshot.Ok or NodeStatusSnapshot.Syncing:
                _startingSince = null;
                // The recent-block strip is left out: it is the bulk of a reading and is stale at once.
                _lastGood = reading with { Details = reading.Details is { } d ? d with { RecentBlocks = null } : null, Refreshing = false };
                _store?.Save(_lastGood, reading.TakenAt);
                return reading;
            default:
                return reading;
        }
    }

    private string? _startupStep;

    private async Task<NodeStatusSnapshot> ReadNodeAsync()
    {
        var takenAt = _clock.GetUtcNow();

        NodeHealth health;
        try
        {
            health = await _health().WaitAsync(_callTimeout, _clock);
        }
        catch (Exception)
        {
            return Unreachable(takenAt);
        }

        if (health.Status == NodeHealth.Unhealthy)
            return Unreachable(takenAt);
        _startupStep = health.StartupStep;

        var tip = TipAsync(takenAt);
        var mempool = TryCall("getmempoolinfo");
        var networkInfo = TryCall("getnetworkinfo");
        var netTotals = TryCall("getnettotals");
        var uptime = TryCall("uptime");
        var mining = TryCall("getmininginfo");
        var txStats = TryCall("getchaintxstats");
        var dd = DigiDollarAsync(health.Blocks);
        await Task.WhenAll(tip, mempool, networkInfo, netTotals, uptime, mining, txStats, dd);
        var (lastBlockAge, tipHeader) = tip.Result;
        var recent = await RecentBlocksAsync(tipHeader);

        var mempoolCount = mempool.Result.ValueKind == JsonValueKind.Object
                           && mempool.Result.TryGetProperty("size", out var size) && size.TryGetInt32(out var count)
            ? Figure<int>.Of(count)
            : Figure<int>.Missing;
        var details = new NodeDetails(
            Mempool: NodeDetailsReader.ReadMempool(mempool.Result),
            Network: NodeDetailsReader.ReadNetwork(networkInfo.Result, netTotals.Result, uptime.Result),
            Chain: NodeDetailsReader.ReadChain(txStats.Result, tipHeader),
            Algorithms: NodeDetailsReader.ReadAlgorithms(mining.Result),
            RecentBlocks: recent);

        decimal? progress = health.Blocks is { } b && health.Headers is { } h && h > 0
            ? Math.Min(1m, Math.Round((decimal)b / h, 6))
            : null;

        return new NodeStatusSnapshot(
            State: health.Status,
            Network: Network,
            NodeVersion: health.NodeVersion,
            RecommendedVersion: health.RecommendedVersion,
            VersionOk: health.VersionOk,
            Blocks: health.Blocks,
            Headers: health.Headers,
            Lag: health.Lag,
            SyncProgress: progress,
            Peers: health.Peers,
            Txindex: health.Txindex,
            LastBlockAgeSeconds: lastBlockAge,
            MempoolTxCount: mempoolCount,
            SizeOnDiskBytes: health.SizeOnDiskBytes is { } bytes ? Figure<long>.Of(bytes) : Figure<long>.Missing,
            Pruned: health.Pruned,
            DigiDollar: dd.Result,
            Build: BuildInfo.Commit,
            TakenAt: takenAt,
            Refreshing: false,
            Details: details,
            TxindexHeight: health.TxindexHeight);
    }

    private string Network => _isTestnet ? "testnet" : "mainnet";

    private NodeStatusSnapshot Unreachable(DateTimeOffset takenAt) => new(
        State: NodeStatusSnapshot.Unreachable,
        Network: Network,
        NodeVersion: null,
        RecommendedVersion: null,
        VersionOk: true,
        Blocks: null,
        Headers: null,
        Lag: null,
        SyncProgress: null,
        Peers: null,
        Txindex: false,
        LastBlockAgeSeconds: Figure<long>.Missing,
        MempoolTxCount: Figure<int>.Missing,
        SizeOnDiskBytes: Figure<long>.Missing,
        Pruned: null,
        DigiDollar: _ddEnabled ? new DdStatus(true, null, null, Figure<decimal>.Missing, null, null) : DdStatus.Off,
        Build: BuildInfo.Commit,
        TakenAt: takenAt,
        Refreshing: false);

    private Task<JsonElement> Call(string method, params object?[] args) =>
        _rpc(method, args).WaitAsync(_callTimeout, _clock);

    /// <summary>The newest block's age, and its header (undefined if it couldn't be read).</summary>
    private async Task<(Figure<long> Age, JsonElement Header)> TipAsync(DateTimeOffset now)
    {
        try
        {
            var hash = (await Call("getbestblockhash")).GetString();
            if (string.IsNullOrEmpty(hash)) return (Figure<long>.Missing, default);
            var header = await Call("getblockheader", hash);
            if (header.ValueKind != JsonValueKind.Object) return (Figure<long>.Missing, default);
            var age = header.TryGetProperty("time", out var time) && time.TryGetInt64(out var unix)
                ? Figure<long>.Of(Math.Max(0, now.ToUnixTimeSeconds() - unix))
                : Figure<long>.Missing;
            return (age, header);
        }
        catch (Exception)
        {
            return (Figure<long>.Missing, default);
        }
    }

    /// <summary>How many recent blocks the page shows.</summary>
    public const int RecentBlockCount = 16;

    // Newest first. Only touched by the one running refresh, so no lock is needed.
    private List<BlockBrief> _recent = [];

    /// <summary>
    /// The last <see cref="RecentBlockCount"/> blocks, newest first. Walks back from the tip through
    /// <c>previousblockhash</c> until it meets a block it already has (matched by hash, so a reorg is followed),
    /// so after the first reading it usually costs one header call per new block.
    /// </summary>
    private async Task<IReadOnlyList<BlockBrief>?> RecentBlocksAsync(JsonElement tipHeader)
    {
        if (NodeDetailsReader.ReadBlock(tipHeader) is not { } tip)
            return _recent.Count > 0 ? _recent : null;

        var fresh = new List<BlockBrief> { tip };
        var header = tipHeader;
        while (fresh.Count < RecentBlockCount)
        {
            var previousHash = NodeDetailsReader.Str(header, "previousblockhash");
            if (previousHash is null) break;
            var known = _recent.FindIndex(b => b.Hash == previousHash);
            if (known >= 0)
            {
                fresh.AddRange(_recent.Skip(known));
                break;
            }
            try { header = await Call("getblockheader", previousHash); }
            catch (Exception) { break; }
            if (NodeDetailsReader.ReadBlock(header) is not { } block) break;
            fresh.Add(block);
        }

        _recent = fresh.Take(RecentBlockCount).ToList();
        return _recent;
    }

    private async Task<DdStatus> DigiDollarAsync(int? nodeHeight)
    {
        if (!_ddEnabled) return DdStatus.Off;

        // All asked at once; any one failing leaves only its own part out (undefined element).
        var deploymentCall = TryCall("getdigidollardeploymentinfo");
        var priceCall = TryCall("getoracleprice");
        var statsCall = TryCall("getdigidollarstats");
        var protectionCall = TryCall("getprotectionstatus");
        var oraclesCall = TryCall("getoracles");
        await Task.WhenAll(deploymentCall, priceCall, statsCall, protectionCall, oraclesCall);
        var deployment = deploymentCall.Result;
        var oracle = priceCall.Result;
        var now = _clock.GetUtcNow().ToUnixTimeSeconds();

        bool? deploymentActive = null;
        if (deployment.ValueKind == JsonValueKind.Object
            && deployment.TryGetProperty("enabled", out var e) && e.ValueKind is JsonValueKind.True or JsonValueKind.False)
            deploymentActive = e.GetBoolean();

        var price = Figure<decimal>.Missing;
        long? age = null;
        bool? nodeStale = null;
        if (oracle.ValueKind == JsonValueKind.Object)
        {
            if (oracle.TryGetProperty("price_usd", out var pu))
            {
                if (pu.ValueKind == JsonValueKind.Number) price = Figure<decimal>.Of(pu.GetDecimal());
                else if (pu.ValueKind == JsonValueKind.String && decimal.TryParse(pu.GetString(),
                             System.Globalization.NumberStyles.Number, System.Globalization.CultureInfo.InvariantCulture, out var parsed))
                    price = Figure<decimal>.Of(parsed);
            }
            (age, nodeStale) = DdHealthMapper.ReadOracleAge(oracle, now);
        }

        int? indexBehind = nodeHeight is { } height && _ddIndex.LastIndexedHeight is { } indexed ? Math.Max(0, height - indexed) : null;
        // Stale when the node says so, or when the price is older than our own limit.
        bool? stale = (nodeStale, age) switch
        {
            (true, _) => true,
            (_, { } ageSeconds) => ageSeconds > _oracleStaleSeconds,
            (false, null) => false,
            _ => null,
        };

        return new DdStatus(true, deploymentActive, indexBehind, price, age, stale,
            System: DdStatusDetails.ReadSystem(statsCall.Result),
            Protection: DdStatusDetails.ReadProtection(protectionCall.Result),
            Oracles: DdStatusDetails.ReadOracles(oraclesCall.Result, oracle, deployment, now));
    }

    /// <summary>The call's result, or an undefined element if it failed or timed out.</summary>
    private async Task<JsonElement> TryCall(string method)
    {
        try { return await Call(method); }
        catch (Exception) { return default; }
    }
}
