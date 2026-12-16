using System.Collections.Concurrent;
using System.Text.Json;
using DigiByte.NodeApi.DigiDollar;
using DigiByte.NodeApi.RpcClient;
using DigiByte.NodeApi.Services;

namespace DigiByte.NodeApi.Tests;

/// <summary>
/// specs/038 T008: the shared status reading (research R2, contracts/status-endpoint.md S1, S2, S5, S6).
/// </summary>
public class NodeStatusServiceTests
{
    private sealed class TestClock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2026, 12, 6, 8, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private sealed class FakeNode
    {
        public ConcurrentDictionary<string, int> Calls { get; } = new();
        public Dictionary<string, Func<Task<JsonElement>>> Answers { get; } = new();
        public Func<Task<NodeHealth>> Health { get; set; } = () => Task.FromResult(Healthy());
        public int HealthCalls;

        public FakeNode(TestClock clock)
        {
            Answers["getbestblockhash"] = () => Json("\"abc\"");
            Answers["getblockheader"] = () => Json($"{{\"time\":{clock.Now.ToUnixTimeSeconds() - 42}}}");
            Answers["getmempoolinfo"] = () => Json("{\"size\":17}");
            Answers["getdigidollardeploymentinfo"] = () => Json("{\"enabled\":true}");
            Answers["getoracleprice"] = () => Json("{\"price_usd\":0.01234,\"age_seconds\":240}");
        }

        /// <summary>Block headers by hash; when set, getblockheader answers from here.</summary>
        public Dictionary<string, string> Headers { get; } = new();

        public Task<JsonElement> Rpc(string method, object?[] args)
        {
            Calls.AddOrUpdate(method, 1, (_, n) => n + 1);
            if (method == "getblockheader" && Headers.Count > 0)
                return Headers.TryGetValue(args[0] as string ?? "", out var header)
                    ? Json(header)
                    : Task.FromException<JsonElement>(new RpcException(-5, "Block not found"));
            return Answers.TryGetValue(method, out var answer)
                ? answer()
                : Task.FromException<JsonElement>(new RpcException(-32601, "Method not found"));
        }

        public Task<NodeHealth> GetHealth()
        {
            Interlocked.Increment(ref HealthCalls);
            return Health();
        }
    }

    private static Task<JsonElement> Json(string json) => Task.FromResult(JsonDocument.Parse(json).RootElement.Clone());

    private static NodeHealth Healthy(int blocks = 100, int headers = 100, string status = NodeHealth.Ok) =>
        new(status, "9.26.0", blocks, headers, Math.Max(0, headers - blocks), 8, true, "9.26.0", true);

    private static (NodeStatusService Service, FakeNode Node, TestClock Clock, DdIndexStatus Index) Create(
        bool dd = false, int oracleStale = NodeStatusService.DefaultOracleStaleSeconds, TimeSpan? timeLimit = null)
    {
        var clock = new TestClock();
        var node = new FakeNode(clock);
        var index = new DdIndexStatus();
        var service = new NodeStatusService(node.Rpc, node.GetHealth, isTestnet: false, ddEnabled: dd, index, clock, oracleStale, timeLimit);
        return (service, node, clock, index);
    }

    [Fact]
    public async Task HundredConcurrentCallers_AskTheNodeOnce()
    {
        var (service, node, _, _) = Create();
        var gate = new TaskCompletionSource<NodeHealth>();
        node.Health = () => gate.Task;

        var calls = Enumerable.Range(0, 100).Select(_ => service.GetAsync()).ToArray();
        gate.SetResult(Healthy());
        var results = await Task.WhenAll(calls);

        Assert.Equal(1, node.HealthCalls);
        Assert.Equal(1, node.Calls["getmempoolinfo"]);
        Assert.Contains(results, r => r.State == NodeStatusSnapshot.Ok);
    }

    [Fact]
    public async Task Reading_IsReusedFor5Seconds_ThenRefreshedOnce()
    {
        var (service, node, clock, _) = Create();

        await service.GetAsync();
        clock.Now = clock.Now.AddSeconds(4);
        await service.GetAsync();
        Assert.Equal(1, node.HealthCalls);

        clock.Now = clock.Now.AddSeconds(2);
        var fresh = await service.GetAsync();
        await service.GetAsync();

        Assert.Equal(2, node.HealthCalls);
        Assert.Equal(clock.Now, fresh.TakenAt);
    }

    [Fact]
    public async Task HealthyNode_FillsEveryFigure()
    {
        var (service, _, _, _) = Create();

        var s = await service.GetAsync();

        Assert.Equal("ok", s.State);
        Assert.Equal("mainnet", s.Network);
        Assert.Equal(100, s.Blocks);
        Assert.Equal(8, s.Peers);
        Assert.True(s.Txindex);
        Assert.Equal(1m, s.SyncProgress);
        Assert.Equal(new Figure<long>(42, true), s.LastBlockAgeSeconds);
        Assert.Equal(new Figure<int>(17, true), s.MempoolTxCount);
        Assert.False(s.DigiDollar.Enabled);
        Assert.False(s.Refreshing);
    }

    [Fact]
    public async Task DiskSize_ComesFromTheHealthReading()
    {
        var (service, node, _, _) = Create();
        node.Health = () => Task.FromResult(Healthy() with { SizeOnDiskBytes = 48_318_382_080, Pruned = false });

        var s = await service.GetAsync();

        Assert.Equal(new Figure<long>(48_318_382_080, true), s.SizeOnDiskBytes);
        Assert.False(s.Pruned);
    }

    [Fact]
    public async Task UnknownDiskSize_IsUnavailable()
    {
        var (service, _, _, _) = Create();

        var s = await service.GetAsync();

        Assert.False(s.SizeOnDiskBytes.Available);
        Assert.Null(s.Pruned);
    }

    [Fact]
    public async Task OneFailingCall_MarksOnlyThatFigure()
    {
        var (service, node, _, _) = Create();
        node.Answers["getmempoolinfo"] = () => Task.FromException<JsonElement>(new RpcException(-1, "boom"));

        var s = await service.GetAsync();

        Assert.Equal("ok", s.State);
        Assert.False(s.MempoolTxCount.Available);
        Assert.Null(s.MempoolTxCount.Value);
        Assert.True(s.LastBlockAgeSeconds.Available);
    }

    [Fact]
    public async Task UnreachableNode_MarksEverythingUnavailable()
    {
        var (service, node, _, _) = Create(dd: true);
        node.Health = () => Task.FromResult(new NodeHealth(NodeHealth.Unhealthy, null, null, null, null, null, false, null, true));

        var s = await service.GetAsync();

        Assert.Equal("unreachable", s.State);
        Assert.Equal(503, s.HttpStatus);
        Assert.False(s.LastBlockAgeSeconds.Available);
        Assert.False(s.MempoolTxCount.Available);
        Assert.False(s.DigiDollar.OraclePriceUsd!.Available);
        Assert.False(node.Calls.ContainsKey("getmempoolinfo"));
    }

    [Fact]
    public async Task HealthThrowing_CountsAsUnreachable()
    {
        var (service, node, _, _) = Create();
        node.Health = () => Task.FromException<NodeHealth>(new HttpRequestException("down"));

        Assert.Equal("unreachable", (await service.GetAsync()).State);
    }

    [Fact]
    public async Task LoadingBlockIndex_IsStarting()
    {
        var (service, node, _, _) = Create();
        node.Health = () => Task.FromResult(new NodeHealth(NodeHealth.Starting, null, null, null, null, null, false, null, true));

        var s = await service.GetAsync();

        Assert.Equal("starting", s.State);
        Assert.Equal(200, s.HttpStatus);
    }

    [Fact]
    public async Task FarBehind_IsSyncing_WithProgress()
    {
        var (service, node, _, _) = Create();
        node.Health = () => Task.FromResult(Healthy(blocks: 750, headers: 1000, status: NodeHealth.Syncing));

        var s = await service.GetAsync();

        Assert.Equal("syncing", s.State);
        Assert.Equal(250, s.Lag);
        Assert.Equal(0.75m, s.SyncProgress);
    }

    [Fact]
    public async Task UnknownHeaders_LeaveProgressEmpty()
    {
        var (service, node, _, _) = Create();
        node.Health = () => Task.FromResult(new NodeHealth(NodeHealth.Syncing, "9.26.0", 10, null, null, 3, false, null, true));

        Assert.Null((await service.GetAsync()).SyncProgress);
    }

    [Fact]
    public async Task TxindexBuilding_PassesItsHeightToThePage()
    {
        var (service, node, _, _) = Create();
        node.Health = () => Task.FromResult(new NodeHealth(
            NodeHealth.Syncing, "9.26.0", 100, 100, 0, 8, false, null, true, TxindexHeight: 40));

        var s = await service.GetAsync();

        Assert.Equal("syncing", s.State);
        Assert.False(s.Txindex);
        Assert.Equal(40, s.TxindexHeight);
    }

    [Fact]
    public async Task DigiDollarOff_HasNoOtherDigiDollarFields()
    {
        var (service, node, _, _) = Create(dd: false);

        var s = await service.GetAsync();

        Assert.Equal(DdStatus.Off, s.DigiDollar);
        Assert.False(node.Calls.ContainsKey("getoracleprice"));
    }

    [Fact]
    public async Task DigiDollarOn_ShowsPriceAgeAndIndex()
    {
        var (service, _, _, index) = Create(dd: true);
        index.Update(tip: 100, networkHeight: 100, lastIndexed: 98);

        var dd = (await service.GetAsync()).DigiDollar;

        Assert.True(dd.Enabled);
        Assert.True(dd.DeploymentActive);
        Assert.Equal(new Figure<decimal>(0.01234m, true), dd.OraclePriceUsd);
        Assert.Equal(240, dd.OracleAgeSeconds);
        Assert.False(dd.OracleStale);
        Assert.Equal(2, dd.IndexBehind);
    }

    [Theory]
    [InlineData(1800, 1801, true)]
    [InlineData(1800, 1800, false)]
    [InlineData(60, 240, true)]
    public async Task OraclePrice_IsStale_PastTheThreshold(int threshold, int age, bool stale)
    {
        var (service, node, _, _) = Create(dd: true, oracleStale: threshold);
        node.Answers["getoracleprice"] = () => Json($"{{\"price_usd\":0.01,\"age_seconds\":{age}}}");

        Assert.Equal(stale, (await service.GetAsync()).DigiDollar.OracleStale);
    }

    /// <summary>What DigiByte Core's getoracleprice really sends (mainnet, 2026-12): a time, not an age.</summary>
    private static Task<JsonElement> RealOracle(long lastUpdateTime, bool isStale) => Json(
        $"{{\"price_micro_usd\":2401,\"price_cents\":0,\"price_usd\":0.002401,\"last_update_height\":24690199," +
        $"\"last_update_time\":{lastUpdateTime},\"validity_blocks\":20,\"is_stale\":{(isStale ? "true" : "false")}," +
        "\"oracle_count\":34,\"status\":\"active\"}");

    [Fact]
    public async Task OracleAge_ComesFromTheLastUpdateTime_WhenTheNodeSendsNoAge()
    {
        var (service, node, clock, _) = Create(dd: true);
        node.Answers["getoracleprice"] = () => RealOracle(clock.Now.ToUnixTimeSeconds() - 95, isStale: false);

        var dd = (await service.GetAsync()).DigiDollar;

        Assert.Equal(new Figure<decimal>(0.002401m, true), dd.OraclePriceUsd);
        Assert.Equal(95, dd.OracleAgeSeconds);
        Assert.False(dd.OracleStale);
    }

    [Fact]
    public async Task OracleIsStale_WhenTheNodeSaysSo_EvenIfRecent()
    {
        var (service, node, clock, _) = Create(dd: true);
        node.Answers["getoracleprice"] = () => RealOracle(clock.Now.ToUnixTimeSeconds() - 30, isStale: true);

        Assert.True((await service.GetAsync()).DigiDollar.OracleStale);
    }

    [Fact]
    public async Task OracleIsStale_WhenOlderThanTheLimit_EvenIfTheNodeSaysNot()
    {
        var (service, node, clock, _) = Create(dd: true, oracleStale: 1800);
        node.Answers["getoracleprice"] = () => RealOracle(clock.Now.ToUnixTimeSeconds() - 1801, isStale: false);

        var dd = (await service.GetAsync()).DigiDollar;

        Assert.Equal(1801, dd.OracleAgeSeconds);
        Assert.True(dd.OracleStale);
    }

    [Fact]
    public async Task OracleTimeInTheFuture_CountsAsJustUpdated()
    {
        var (service, node, clock, _) = Create(dd: true);
        node.Answers["getoracleprice"] = () => RealOracle(clock.Now.ToUnixTimeSeconds() + 20, isStale: false);

        var dd = (await service.GetAsync()).DigiDollar;

        Assert.Equal(0, dd.OracleAgeSeconds);
        Assert.False(dd.OracleStale);
    }

    /// <summary>A chain of headers h{from}..h{to}, each pointing at the one before.</summary>
    private static void Chain(FakeNode node, int from, int to, string prefix = "h")
    {
        for (var h = from; h <= to; h++)
            node.Headers[$"{prefix}{h}"] = NodeDetailsTests.Header(h, $"{prefix}{h}", h == from ? null : $"{prefix}{h - 1}",
                NodeDetailsReader.Algorithms[h % 5], txs: h % 3 + 1);
    }

    [Fact]
    public async Task NodeDetails_AreRead_FromTheNode()
    {
        var (service, node, _, _) = Create();
        node.Answers["getmempoolinfo"] = () => Json(NodeDetailsTests.Mempool);
        node.Answers["getnetworkinfo"] = () => Json(NodeDetailsTests.NetworkInfo);
        node.Answers["getnettotals"] = () => Json(NodeDetailsTests.NetTotals);
        node.Answers["uptime"] = () => Json("11856");
        node.Answers["getmininginfo"] = () => Json(NodeDetailsTests.Mining);
        node.Answers["getchaintxstats"] = () => Json(NodeDetailsTests.TxStats);

        var s = await service.GetAsync();

        Assert.Equal(1, s.MempoolTxCount.Value);
        Assert.Equal(1143, s.Details!.Mempool!.Bytes);
        Assert.Equal(16, s.Details.Network!.PeersOut);
        Assert.Equal(5, s.Details.Algorithms!.Count);
        Assert.Equal(55_066_509, s.Details.Chain!.TxCount);
    }

    [Fact]
    public async Task NodeDetails_FailingCalls_LeaveOnlyTheirPartOut()
    {
        var (service, _, _, _) = Create(); // the fake node answers none of the detail calls

        var s = await service.GetAsync();

        Assert.Equal("ok", s.State);
        Assert.Null(s.Details!.Network);
        Assert.Null(s.Details.Algorithms);
        Assert.Equal(17, s.MempoolTxCount.Value);
    }

    [Fact]
    public async Task RecentBlocks_WalkBackFromTheTip_NewestFirst()
    {
        var (service, node, _, _) = Create();
        Chain(node, 100, 140);
        node.Answers["getbestblockhash"] = () => Json("\"h140\"");

        var recent = (await service.GetAsync()).Details!.RecentBlocks!;

        Assert.Equal(NodeStatusService.RecentBlockCount, recent.Count);
        Assert.Equal(Enumerable.Range(0, 16).Select(i => 140 - i), recent.Select(b => b.Height));
        Assert.Equal(NodeDetailsReader.Algorithms[140 % 5], recent[0].Algo);
    }

    [Fact]
    public async Task RecentBlocks_AfterTheFirstReading_AskOnlyForNewHeaders()
    {
        var (service, node, clock, _) = Create();
        Chain(node, 100, 142);
        node.Answers["getbestblockhash"] = () => Json("\"h140\"");
        await service.GetAsync();
        var before = node.Calls.GetValueOrDefault("getblockheader");

        node.Answers["getbestblockhash"] = () => Json("\"h142\"");
        clock.Now = clock.Now.AddSeconds(6);
        var recent = (await service.GetAsync()).Details!.RecentBlocks!;

        Assert.Equal(2, node.Calls.GetValueOrDefault("getblockheader") - before); // the tip, and 141; 140 was known
        Assert.Equal(Enumerable.Range(0, 16).Select(i => 142 - i), recent.Select(b => b.Height));
    }

    [Fact]
    public async Task RecentBlocks_FollowAReorg_ByHash()
    {
        var (service, node, clock, _) = Create();
        Chain(node, 100, 140);
        node.Answers["getbestblockhash"] = () => Json("\"h140\"");
        await service.GetAsync();

        // A competing chain replaces 139 and 140 with r139, r140, r141, on top of h138.
        node.Headers["r139"] = NodeDetailsTests.Header(139, "r139", "h138", "odo");
        node.Headers["r140"] = NodeDetailsTests.Header(140, "r140", "r139", "odo");
        node.Headers["r141"] = NodeDetailsTests.Header(141, "r141", "r140", "odo");
        node.Answers["getbestblockhash"] = () => Json("\"r141\"");
        clock.Now = clock.Now.AddSeconds(6);
        var recent = (await service.GetAsync()).Details!.RecentBlocks!;

        Assert.Equal(["r141", "r140", "r139", "h138"], recent.Take(4).Select(b => b.Hash));
        Assert.Equal(16, recent.Count);
    }

    [Fact]
    public async Task RecentBlocks_StopAtTheFirstBlock_OfAShortChain()
    {
        var (service, node, _, _) = Create();
        Chain(node, 0, 4);
        node.Answers["getbestblockhash"] = () => Json("\"h4\"");

        var recent = (await service.GetAsync()).Details!.RecentBlocks!;

        Assert.Equal([4, 3, 2, 1, 0], recent.Select(b => b.Height));
    }

    [Fact]
    public async Task DigiDollarDetails_AreRead_FromTheNode()
    {
        var (service, node, _, _) = Create(dd: true);
        node.Answers["getdigidollarstats"] = () => Json(DdStatusDetailsTests.Stats);
        node.Answers["getprotectionstatus"] = () => Json(DdStatusDetailsTests.Protection);
        node.Answers["getoracles"] = () => Json(DdStatusDetailsTests.Oracles);
        node.Answers["getdigidollardeploymentinfo"] = () => Json(DdStatusDetailsTests.Deployment);

        var dd = (await service.GetAsync()).DigiDollar;

        Assert.Equal(661, dd.System!.Positions);
        Assert.Equal("secure", dd.Protection!.Overall);
        Assert.Equal(3, dd.Oracles!.List.Count);
        Assert.True(dd.DeploymentActive);
    }

    [Fact]
    public async Task DigiDollarDetails_OneFailingCall_LeavesOnlyItsPartOut()
    {
        var (service, node, _, _) = Create(dd: true);
        node.Answers["getdigidollarstats"] = () => Json(DdStatusDetailsTests.Stats);
        node.Answers["getoracles"] = () => Json(DdStatusDetailsTests.Oracles);
        // getprotectionstatus is not answered: the fake node errors for it.

        var dd = (await service.GetAsync()).DigiDollar;

        Assert.NotNull(dd.System);
        Assert.Null(dd.Protection);
        Assert.NotNull(dd.Oracles);
        Assert.Equal(new Figure<decimal>(0.01234m, true), dd.OraclePriceUsd);
    }

    [Fact]
    public async Task DigiDollarOff_AsksForNoDetails()
    {
        var (service, node, _, _) = Create(dd: false);

        await service.GetAsync();

        Assert.False(node.Calls.ContainsKey("getoracles"));
        Assert.False(node.Calls.ContainsKey("getdigidollarstats"));
    }

    [Theory]
    [InlineData("{\"price_usd\":0.01,\"is_stale\":false}", false)]
    [InlineData("{\"price_usd\":0.01,\"is_stale\":true}", true)]
    [InlineData("{\"price_usd\":0.01}", null)]
    public async Task OracleWithNoTime_UsesTheNodesWordAlone(string answer, bool? stale)
    {
        var (service, node, _, _) = Create(dd: true);
        node.Answers["getoracleprice"] = () => Json(answer);

        var dd = (await service.GetAsync()).DigiDollar;

        Assert.Null(dd.OracleAgeSeconds);
        Assert.Equal(stale, dd.OracleStale);
    }

    [Fact]
    public async Task HangingCall_ReturnsThePreviousReading_WithinTheTimeLimit()
    {
        var limit = TimeSpan.FromMilliseconds(300);
        var clock = new TestClock();
        var node = new FakeNode(clock);
        var service = new NodeStatusService(node.Rpc, node.GetHealth, false, false, new DdIndexStatus(), clock, 1800, limit);
        var first = await service.GetAsync();

        clock.Now = clock.Now.AddSeconds(6);
        SlowHealthThenHangingMempool(node);
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var second = await service.GetAsync();
        sw.Stop();

        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(3), $"took {sw.Elapsed}");
        Assert.True(second.Refreshing);
        Assert.Equal(first.TakenAt, second.TakenAt);
    }

    [Fact]
    public async Task FirstCall_WithTheNodeHanging_AnswersUnreachable_WithinTheTimeLimit()
    {
        var limit = TimeSpan.FromMilliseconds(300);
        var clock = new TestClock();
        var node = new FakeNode(clock);
        SlowHealthThenHangingMempool(node);
        var service = new NodeStatusService(node.Rpc, node.GetHealth, false, false, new DdIndexStatus(), clock, 1800, limit);

        var sw = System.Diagnostics.Stopwatch.StartNew();
        var s = await service.GetAsync();
        sw.Stop();

        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(3), $"took {sw.Elapsed}");
        Assert.Equal("unreachable", s.State);
        Assert.True(s.Refreshing);
        Assert.False(s.MempoolTxCount.Available);
    }

    /// <summary>
    /// Each call alone stays inside its own timeout (0.8 of the limit), but together they run past the limit:
    /// health takes 2/3 of it, then the mempool call hangs. Only the overall limit can answer in time.
    /// </summary>
    private static void SlowHealthThenHangingMempool(FakeNode node)
    {
        node.Health = async () => { await Task.Delay(200); return Healthy(); };
        node.Answers["getmempoolinfo"] = () => new TaskCompletionSource<JsonElement>().Task;
    }

    [Fact]
    public async Task HungHealthCall_TimesOut_AsUnreachable()
    {
        var clock = new TestClock();
        var node = new FakeNode(clock) { Health = () => new TaskCompletionSource<NodeHealth>().Task };
        var service = new NodeStatusService(node.Rpc, node.GetHealth, false, false, new DdIndexStatus(), clock, 1800,
            TimeSpan.FromMilliseconds(300));

        var sw = System.Diagnostics.Stopwatch.StartNew();
        var s = await service.GetAsync();
        sw.Stop();

        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(3), $"took {sw.Elapsed}");
        Assert.Equal("unreachable", s.State);
    }

    [Fact]
    public async Task CallersDuringARefresh_GetThePreviousReading_MarkedRefreshing()
    {
        var (service, node, clock, _) = Create();
        var first = await service.GetAsync();
        clock.Now = clock.Now.AddSeconds(6);
        var gate = new TaskCompletionSource<NodeHealth>();
        node.Health = () => gate.Task;

        var refreshing = service.GetAsync(); // starts the refresh and waits for it
        var during = await service.GetAsync();
        gate.SetResult(Healthy());
        var after = await refreshing;

        Assert.True(during.Refreshing);
        Assert.Equal(first.TakenAt, during.TakenAt);
        Assert.False(after.Refreshing);
        Assert.Equal(2, node.HealthCalls);
    }
}
