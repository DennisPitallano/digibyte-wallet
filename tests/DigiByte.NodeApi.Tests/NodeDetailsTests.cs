using System.Text.Json;
using DigiByte.NodeApi.Services;

namespace DigiByte.NodeApi.Tests;

/// <summary>specs/038: node detail on the status page, read from the node's real (mainnet, 2026-12) answers.</summary>
public class NodeDetailsTests
{
    private static JsonElement J(string json) => JsonDocument.Parse(json).RootElement.Clone();

    internal const string Mempool = """
        {"loaded":true,"size":1,"bytes":1143,"usage":2592,"total_fee":0.11430000,"maxmempool":50000000,
         "mempoolminfee":0.00100000,"minrelaytxfee":0.00100000}
        """;

    internal const string NetworkInfo = """
        {"version":92607,"protocolversion":70019,"connections":18,"connections_in":2,"connections_out":16,
         "networks":[{"name":"ipv4","reachable":true},{"name":"ipv6","reachable":true},{"name":"onion","reachable":false}],
         "localaddresses":[{"address":"203.0.113.50","port":12024}],"warnings":""}
        """;

    internal const string NetTotals = """{"totalbytesrecv":34242980,"totalbytessent":23008301}""";

    internal const string Mining = """
        {"difficulties":{"sha256d":430655263.5584245,"scrypt":206760.8871183697,"skein":5299664.2834213,"qubit":425265.2652611767,"odo":107321.5662560284},
         "networkhashesps":{"sha256d":3.08834316454987e+16,"scrypt":13309650947392.62,"skein":400252849466070.3,"qubit":36321078599268.96,"odo":7972270890611.943}}
        """;

    internal const string TxStats = """{"txcount":55066509,"txrate":0.09032382447781401}""";

    internal static string Header(int height, string hash, string? previous, string algo = "skein", int txs = 2, long time = 1796593949) =>
        $$"""{"hash":"{{hash}}","height":{{height}},"time":{{time}},"pow_algo":"{{algo}}","nTx":{{txs}}{{(previous is null ? "" : $",\"previousblockhash\":\"{previous}\"")}}}""";

    [Fact]
    public void Mempool_IsRead()
    {
        var m = NodeDetailsReader.ReadMempool(J(Mempool))!;

        Assert.Equal(1143, m.Bytes);
        Assert.Equal(2592, m.UsageBytes);
        Assert.Equal(50_000_000, m.MaxBytes);
        Assert.Equal(0.1143m, m.TotalFeeDgb);
        Assert.Equal(0.001m, m.MinFeeDgbPerKb);
    }

    [Fact]
    public void Network_IsRead_WithoutAddresses()
    {
        var n = NodeDetailsReader.ReadNetwork(J(NetworkInfo), J(NetTotals), J("11856"))!;

        Assert.Equal(2, n.PeersIn);
        Assert.Equal(16, n.PeersOut);
        Assert.Equal(70019, n.ProtocolVersion);
        Assert.Equal(["ipv4", "ipv6"], n.Reachable);
        Assert.Equal(34_242_980, n.BytesReceived);
        Assert.Equal(23_008_301, n.BytesSent);
        Assert.Equal(11_856, n.UptimeSeconds);
        Assert.Null(n.Warnings); // "" is no warning
        Assert.DoesNotContain("203.0.113.50", JsonSerializer.Serialize(n));
    }

    [Fact]
    public void Network_WithOnlyUptime_StillReads_AndWithNothing_IsNull()
    {
        Assert.Equal(60, NodeDetailsReader.ReadNetwork(default, default, J("60"))!.UptimeSeconds);
        Assert.Null(NodeDetailsReader.ReadNetwork(default, default, default));
    }

    [Fact]
    public void Algorithms_AreReadInTheUsualOrder()
    {
        var a = NodeDetailsReader.ReadAlgorithms(J(Mining))!;

        Assert.Equal(["sha256d", "scrypt", "skein", "qubit", "odo"], a.Select(x => x.Name));
        Assert.Equal(206760.8871183697m, a[1].Difficulty);
        Assert.Equal(3.08834316454987e+16, a[0].HashesPerSecond);
    }

    [Fact]
    public void Algorithms_KeepAnUnknownOne_AtTheEnd()
    {
        var a = NodeDetailsReader.ReadAlgorithms(J("""{"difficulties":{"newalgo":5,"scrypt":1}}"""))!;

        Assert.Equal(["scrypt", "newalgo"], a.Select(x => x.Name));
    }

    [Fact]
    public void Chain_ComesFromTheTxStats_AndTheTipHeader()
    {
        var c = NodeDetailsReader.ReadChain(J(TxStats), J(Header(24690965, "aa", "bb", "skein", 2)))!;

        Assert.Equal(55_066_509, c.TxCount);
        Assert.Equal(0.09032382447781401m, c.TxPerSecond);
        Assert.Equal("skein", c.TipAlgo);
        Assert.Equal(2, c.TipTxs);
    }

    [Theory]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("7")]
    public void WrongShapes_GiveNothing(string json)
    {
        var e = J(json);

        Assert.Null(NodeDetailsReader.ReadMempool(e));
        Assert.Null(NodeDetailsReader.ReadAlgorithms(e));
        Assert.Null(NodeDetailsReader.ReadChain(e, e));
        Assert.Null(NodeDetailsReader.ReadBlock(e));
    }
}
