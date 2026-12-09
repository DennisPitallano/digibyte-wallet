using DigiByte.Crypto.Networks;
using DigiByte.NodeApi.Coins;
using NBitcoin;

namespace DigiByte.NodeApi.Tests;

/// <summary>
/// The coin index behind /api/address: one scan seeds an address, blocks keep it current, a reorg starts it over, and a
/// spent coin is never served.
/// </summary>
public class CoinIndexTests
{
    private static readonly Network Net = DigiByteNetwork.Mainnet;

    private sealed class Env
    {
        public FakeChainSource Chain { get; } = new();
        public int Scans { get; private set; }
        public List<string> Scanned { get; } = [];

        /// <summary>The UTXO set the next scan reads, and the block it reads it at (default: the tip).</summary>
        public Dictionary<string, List<IndexedCoin>> Utxos { get; } = new(StringComparer.Ordinal);
        public int? ScanHeight { get; set; }

        /// <summary>Runs while the scan is "in flight": blocks can arrive here.</summary>
        public Action? DuringScan { get; set; }

        public CoinIndex Index { get; }

        public Env()
        {
            Index = new CoinIndex(Chain, (addresses, _) =>
            {
                Scans++;
                Scanned.AddRange(addresses);
                var height = ScanHeight ?? Chain.Tip;
                var coins = addresses.SelectMany(a => Utxos.TryGetValue(a, out var l) ? l : []).ToList();
                var best = Chain.Blocks[height].Hash;
                DuringScan?.Invoke();
                return Task.FromResult(new CoinScan(height, best, coins));
            }, [Net]);
        }
    }

    private static BitcoinAddress NewAddress() => new Key().PubKey.GetAddress(ScriptPubKeyType.Segwit, Net);

    private static string Hash(int height, string branch = "a") => $"{branch}{height}".PadLeft(64, '0');

    private static Transaction Pay(BitcoinAddress to, long sats, params OutPoint[] spends)
    {
        var tx = Net.CreateTransaction();
        foreach (var op in spends) tx.Inputs.Add(new TxIn(op));
        if (spends.Length == 0) tx.Inputs.Add(new TxIn(new OutPoint(RandomUtils.GetUInt256(), 0)));
        tx.Outputs.Add(new TxOut(Money.Satoshis(sats), to));
        return tx;
    }

    private static IndexedCoin Coin(BitcoinAddress a, Transaction tx, int vout, int height) =>
        new(tx.GetHash().ToString(), vout, tx.Outputs[vout].Value.Satoshi, height, a.ScriptPubKey.ToHex());

    private static Env WithChain(int tip)
    {
        var env = new Env();
        for (var h = 0; h <= tip; h++) env.Chain.AddBlock(h, Hash(h));
        return env;
    }

    [Fact]
    public async Task OneScanSeedsAnAddress_ThenBlocksKeepItCurrent()
    {
        var env = WithChain(100);
        var me = NewAddress();
        var funding = Pay(me, 5_000_000_000);
        env.Utxos[me.ToString()] = [Coin(me, funding, 0, 90)];

        var first = await env.Index.GetAsync([me.ToString()], default);
        Assert.Equal(1, env.Scans);
        Assert.Equal(5_000_000_000, first!.Coins.Single().Coin.Sats);

        // A payment in, and the first coin spent, in the next two blocks: no second scan, both seen.
        var incoming = Pay(me, 1_000_000_000);
        env.Chain.AddBlock(101, Hash(101), incoming);
        var spend = Pay(NewAddress(), 4_000_000_000, new OutPoint(funding.GetHash(), 0));
        env.Chain.AddBlock(102, Hash(102), spend);

        var later = await env.Index.GetAsync([me.ToString()], default);
        Assert.Equal(1, env.Scans);
        Assert.Equal(102, later!.Height);
        var only = Assert.Single(later.Coins);
        Assert.Equal(incoming.GetHash().ToString(), only.Coin.Txid);
        Assert.Equal(101, only.Coin.Height);
        Assert.Equal(me.ToString(), only.Address);
    }

    [Fact]
    public async Task ACoinPaidAndSpentInTheSameBlock_IsNeverListed()
    {
        var env = WithChain(10);
        var me = NewAddress();
        await env.Index.GetAsync([me.ToString()], default);

        var pay = Pay(me, 700);
        var spend = Pay(NewAddress(), 600, new OutPoint(pay.GetHash(), 0));
        env.Chain.AddBlock(11, Hash(11), pay, spend);

        Assert.Empty((await env.Index.GetAsync([me.ToString()], default))!.Coins);
    }

    [Fact]
    public async Task BlocksThatArriveDuringTheScan_AreReplayedForTheNewAddress()
    {
        var env = WithChain(50);
        var me = NewAddress();
        var old = Pay(me, 1_000);
        env.Utxos[me.ToString()] = [Coin(me, old, 0, 40)];
        var spend = Pay(NewAddress(), 900, new OutPoint(old.GetHash(), 0));
        var fresh = Pay(me, 2_000);
        // The scan reads block 50; blocks 51 (spends the old coin) and 52 (pays the address) land while it runs.
        env.DuringScan = () =>
        {
            env.Chain.AddBlock(51, Hash(51), spend);
            env.Chain.AddBlock(52, Hash(52), fresh);
        };

        var answer = await env.Index.GetAsync([me.ToString()], default);

        var only = Assert.Single(answer!.Coins);
        Assert.Equal(fresh.GetHash().ToString(), only.Coin.Txid);
        Assert.Equal(52, answer.Height);
    }

    [Fact]
    public async Task AReorg_StartsOver_AndACoinOnlyOnTheDeadBranchIsNotServed()
    {
        var env = WithChain(20);
        var me = NewAddress();
        await env.Index.GetAsync([me.ToString()], default);
        var onDeadBranch = Pay(me, 3_000);
        env.Chain.AddBlock(21, Hash(21), onDeadBranch);
        Assert.Single((await env.Index.GetAsync([me.ToString()], default))!.Coins);

        // Block 21 is replaced by another branch without that payment; the UTXO set has no coin for the address.
        env.Chain.AddBlock(21, Hash(21, "b"));
        env.Chain.AddBlock(22, Hash(22, "b"));
        env.Utxos.Clear();

        var after = await env.Index.GetAsync([me.ToString()], default);
        Assert.Empty(after!.Coins);
        Assert.Equal(2, env.Scans); // seeded again after the reorg
    }

    [Fact]
    public async Task AScanWhoseBlockLeftTheChain_IsNotServed()
    {
        var env = WithChain(30);
        var me = NewAddress();
        env.Utxos[me.ToString()] = [Coin(me, Pay(me, 100), 0, 30)];
        // While the scan runs, block 30 (the one it read) is replaced.
        env.DuringScan = () => env.Chain.AddBlock(30, Hash(30, "b"));

        Assert.Null(await env.Index.GetAsync([me.ToString()], default)); // the endpoint scans again instead
    }

    [Fact]
    public async Task OnlyAddressesNotTrackedYet_AreScanned()
    {
        var env = WithChain(5);
        var a = NewAddress();
        var b = NewAddress();
        await env.Index.GetAsync([a.ToString()], default);
        env.Scanned.Clear();

        await env.Index.GetAsync([a.ToString(), b.ToString()], default);

        Assert.Equal([b.ToString()], env.Scanned);
        await env.Index.GetAsync([a.ToString(), b.ToString()], default);
        Assert.Equal(2, env.Scans);
    }

    [Fact]
    public async Task AnAddressTheIndexCantRead_LeavesTheRequestToTheScan()
    {
        var env = WithChain(5);
        Assert.Null(await env.Index.GetAsync(["not-an-address", NewAddress().ToString()], default));
        Assert.Equal(0, env.Scans);
    }

    [Fact]
    public async Task FarBehind_StartsOverRatherThanFetchEveryBlock()
    {
        var env = WithChain(10);
        var me = NewAddress();
        await env.Index.GetAsync([me.ToString()], default);
        for (var h = 11; h <= 10 + CoinIndex.MaxReplay + 1; h++) env.Chain.AddBlock(h, Hash(h));
        env.Chain.FetchedBlocks.Clear();

        await env.Index.GetAsync([me.ToString()], default);

        Assert.Empty(env.Chain.FetchedBlocks);
        Assert.Equal(2, env.Scans);
    }
}
