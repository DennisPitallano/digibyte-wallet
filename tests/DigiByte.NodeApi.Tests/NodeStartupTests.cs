using System.Collections.Concurrent;
using System.Text.Json;
using DigiByte.NodeApi.DigiDollar;
using DigiByte.NodeApi.RpcClient;
using DigiByte.NodeApi.Services;

namespace DigiByte.NodeApi.Tests;

/// <summary>
/// The status reading while the node starts: the node's own step, its progress, how long it has been starting, and the last
/// reading from before the restart (kept on disk so it survives a NodeApi restart too).
/// </summary>
public class NodeStartupTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "nodeapi-startup-" + Guid.NewGuid().ToString("N"));
    private string File => Path.Combine(_dir, "last-status.json");

    public void Dispose()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
    }

    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2026, 12, 10, 8, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private sealed class Node
    {
        public NodeHealth Health { get; set; } = Up(24_707_194);
        public ConcurrentDictionary<string, int> Calls { get; } = new();

        public static NodeHealth Up(int blocks) =>
            new(NodeHealth.Ok, "9.26.7", blocks, blocks, 0, 8, true, "9.26.7", true, SizeOnDiskBytes: 61_000_000_000, Pruned: false);

        public static NodeHealth Starting(string? step) =>
            new(NodeHealth.Starting, null, null, null, null, null, false, "9.26.7", true, StartupStep: step);

        public Task<JsonElement> Rpc(string method, object?[] args)
        {
            Calls.AddOrUpdate(method, 1, (_, n) => n + 1);
            if (Health.Status == NodeHealth.Starting)
                return Task.FromException<JsonElement>(new RpcException(-28, Health.StartupStep ?? "Loading"));
            var json = method switch
            {
                "getbestblockhash" => "\"abc\"",
                "getblockheader" => "{\"time\":1796889600,\"height\":24707194}",
                "getmempoolinfo" => "{\"size\":17,\"bytes\":9000,\"usage\":40000,\"total_fee\":0.1,\"mempoolminfee\":0.0001}",
                "getdigidollardeploymentinfo" => "{\"enabled\":true}",
                "getoracleprice" => "{\"price_usd\":0.01234,\"age_seconds\":240}",
                _ => null,
            };
            return json is null
                ? Task.FromException<JsonElement>(new RpcException(-32601, "Method not found"))
                : Task.FromResult(JsonDocument.Parse(json).RootElement.Clone());
        }
    }

    private NodeStatusService Service(Node node, Clock clock, bool dd = true) =>
        new(node.Rpc, () => Task.FromResult(node.Health), isTestnet: false, ddEnabled: dd, new DdIndexStatus(), clock,
            store: new LastStatusStore(File));

    [Theory]
    [InlineData("Reconstructing oracle prices: 37305 of 172800 blocks", 37305L, 172800L)]
    [InlineData("Verifying blocks… 45%", 45L, 100L)]
    [InlineData("Rescanning 1,234 of 5,000", 1234L, 5000L)]
    [InlineData("Loading block index: 180224 records", null, null)]
    [InlineData("Loading wallet", null, null)]
    public void Progress_IsReadFromTheStep(string step, long? done, long? total)
    {
        var s = NodeStartup.From(step, DateTimeOffset.UnixEpoch);
        Assert.Equal(step, s.Step);
        Assert.Equal(done, s.Done);
        Assert.Equal(total, s.Total);
    }

    [Fact]
    public async Task WhileStarting_TheReadingHasTheStep_TheStartTime_AndTheFiguresFromBefore()
    {
        var clock = new Clock();
        var node = new Node();
        var service = Service(node, clock);
        await service.GetAsync(); // up at 24,707,194

        node.Health = Node.Starting("Loading block index: 180224 records");
        clock.Now = clock.Now.AddMinutes(1);
        var first = await service.GetAsync();
        node.Health = Node.Starting("Reconstructing oracle prices: 37305 of 172800 blocks");
        clock.Now = clock.Now.AddMinutes(6);
        var later = await service.GetAsync();

        Assert.Equal(NodeStatusSnapshot.Starting, later.State);
        Assert.Null(later.Blocks);                                         // the reading itself stays honest
        Assert.Equal("Reconstructing oracle prices: 37305 of 172800 blocks", later.Startup!.Step);
        Assert.Equal(37305, later.Startup.Done);
        Assert.Equal(first.Startup!.Since, later.Startup.Since);           // since the first starting reading
        Assert.Equal(24_707_194, later.LastGood!.Blocks);
        Assert.Equal("9.26.7", later.LastGood.NodeVersion);
        Assert.Null(later.LastGood.Details!.RecentBlocks);                 // the block strip isn't kept
        Assert.NotNull(later.LastGood.Details.Mempool);
        Assert.Null(later.LastGood.LastGood);
    }

    [Fact]
    public async Task OnceUp_TheStartupPartsGo_AndANewStartCountsAgain()
    {
        var clock = new Clock();
        var node = new Node { Health = Node.Starting("Loading block index") };
        var service = Service(node, clock);
        var starting = await service.GetAsync();

        node.Health = Node.Up(24_707_200);
        clock.Now = clock.Now.AddMinutes(10);
        var up = await service.GetAsync();
        Assert.Null(up.Startup);
        Assert.Null(up.LastGood);

        node.Health = Node.Starting("Loading block index");
        clock.Now = clock.Now.AddMinutes(10);
        var again = await service.GetAsync();
        Assert.Equal(clock.Now, again.Startup!.Since);
        Assert.NotEqual(starting.Startup!.Since, again.Startup.Since);
        Assert.Equal(24_707_200, again.LastGood!.Blocks);
    }

    [Fact]
    public async Task TheLastReading_SurvivesANodeApiRestart()
    {
        var clock = new Clock();
        var node = new Node();
        await Service(node, clock).GetAsync();
        Assert.True(System.IO.File.Exists(File));

        // NodeApi restarts with the node: a new service, the node starting.
        node.Health = Node.Starting("Loading block index: 638976 records");
        clock.Now = clock.Now.AddMinutes(3);
        var reading = await Service(node, clock).GetAsync();

        Assert.Equal(24_707_194, reading.LastGood!.Blocks);
        Assert.Equal(61_000_000_000, reading.LastGood.SizeOnDiskBytes.Value);
        Assert.True(reading.LastGood.DigiDollar.Enabled);
        Assert.Equal(0.01234m, reading.LastGood.DigiDollar.OraclePriceUsd!.Value);
    }

    [Fact]
    public async Task NoFile_OrAnUnreadableOne_IsJustNoEarlierReading()
    {
        Directory.CreateDirectory(_dir);
        await System.IO.File.WriteAllTextAsync(File, "{ not json");
        var node = new Node { Health = Node.Starting("Loading block index") };

        var reading = await Service(node, new Clock()).GetAsync();

        Assert.Null(reading.LastGood);
        Assert.Equal("Loading block index", reading.Startup!.Step);
    }

    [Fact]
    public async Task TheJson_HasStartupAndLastGood_OnlyWhileStarting()
    {
        var clock = new Clock();
        var node = new Node();
        var service = Service(node, clock);
        var json = new JsonSerializerOptions(JsonSerializerDefaults.Web);

        var up = JsonSerializer.Serialize(await service.GetAsync(), json);
        node.Health = Node.Starting("Verifying blocks… 45%");
        clock.Now = clock.Now.AddMinutes(1);
        var starting = JsonSerializer.Serialize(await service.GetAsync(), json);

        Assert.DoesNotContain("\"startup\"", up);
        Assert.DoesNotContain("\"lastGood\"", up);
        Assert.Contains("\"startup\":{\"step\":\"Verifying blocks", starting);
        Assert.Contains("\"done\":45,\"total\":100", starting);
        Assert.Contains("\"lastGood\":{", starting);
    }
}
