using System.Buffers.Binary;
using System.Text.Json;
using DigiByte.Crypto.DigiDollar;
using DigiByte.NodeApi.DigiDollar;
using DigiByte.NodeApi.RpcClient;
using Microsoft.AspNetCore.Http;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using NBitcoin;
using static DigiByte.NodeApi.Tests.DdVaultTestTx;

namespace DigiByte.NodeApi.Tests;

/// <summary>The oracle price a vault was minted and redeemed at, read from block coinbases, and what the vault list says of it.</summary>
public class DdVaultPriceTests : IDisposable
{
    // Mainnet block 24,707,799's oracle output: $0.002351 a DGB (2,351 micro-USD), epoch 617,694.
    private const string MainnetBundle =
        "6abf01034c5a0528400ca000de6c09002f0900000000000078ae196b00000000035a78cdde43b7729f70d143df9893796151f40887e44f056e83" +
        "a6619b2a1a61279400bf84dd444b276e0a77f4e100a916ff265b75fd6dc7cfd86703ff58c9f2";

    private readonly DdIndexStore _store = DdIndexStore.InMemory();
    private readonly FakeChainSource _chain = new();

    public void Dispose() => _store.Dispose();

    private DdIndexSync Sync() => new(_store, _chain, Net, 100);

    /// <summary>A version-3 oracle output for <paramref name="microUsd"/>, shaped like mainnet's.</summary>
    private static Script Bundle(long microUsd, byte version = 3)
    {
        var payload = new byte[90];
        payload[0] = 5;
        BinaryPrimitives.WriteUInt32LittleEndian(payload.AsSpan(6), 617_694);
        BinaryPrimitives.WriteInt64LittleEndian(payload.AsSpan(10), microUsd);
        BinaryPrimitives.WriteInt64LittleEndian(payload.AsSpan(18), 1_796_845_176);
        return new Script(OpcodeType.OP_RETURN, (OpcodeType)0xbf, Op.GetPushOp([version]), Op.GetPushOp(payload));
    }

    private static Transaction Coinbase(long? microUsd, int height)
    {
        var tx = Net.CreateTransaction();
        tx.Inputs.Add(new TxIn(new OutPoint(), new Script(Op.GetPushOp(height))));
        tx.Outputs.Add(Money.Coins(100), new Key().PubKey.GetScriptPubKey(ScriptPubKeyType.Segwit));
        if (microUsd is { } p) tx.Outputs.Add(Money.Zero, Bundle(p));
        return tx;
    }

    private static Transaction Tier0Mint(int seed = 1) => Mint(Owner(seed), 10_000, 0, UnlockFor(0, 150));

    // ---------- reading the coinbase ----------

    [Fact]
    public void ReadsTheMainnetBundle()
    {
        var price = DdOraclePrice.FromScript(Script.FromHex(MainnetBundle));
        Assert.Equal(new DdBlockPrice(2_351, 617_694, 1_796_845_176), price);
    }

    [Fact]
    public void OtherOutputs_AreNotPrices()
    {
        Assert.Null(DdOraclePrice.FromScript(Script.FromHex("6a24aa21a9ede2f61c3f71d1defd3fa999dfa36953755c690689799962b48bebd836974e8cf9")));
        Assert.Null(DdOraclePrice.FromScript(new Key().PubKey.GetScriptPubKey(ScriptPubKeyType.Legacy)));
        Assert.Null(DdOraclePrice.FromScript(Bundle(2_351, version: 4)));
        Assert.Null(DdOraclePrice.FromScript(Bundle(0)));
        Assert.Null(DdOraclePrice.FromScript(new Script(OpcodeType.OP_RETURN, (OpcodeType)0xbf, Op.GetPushOp([3]), Op.GetPushOp([5, 1, 2]))));
    }

    [Fact]
    public void ABlock_WithoutACoinbaseFirst_HasNoPrice()
    {
        var block = new ChainBlock(1, "h1", 0, [FakeChainSource.ToChainTx(Tier0Mint())]);
        Assert.Null(DdOraclePrice.FromBlock(block, Net));
        Assert.Null(DdOraclePrice.FromBlock(new ChainBlock(1, "h1", 0, []), Net));
    }

    // ---------- indexing ----------

    [Fact]
    public async Task AMint_TakesItsBlocksPrice_AndARedeem_TheOneInForceThen()
    {
        var mint = Tier0Mint();
        _chain.AddBlock(100, "h100", Coinbase(2_500, 100), mint);
        _chain.AddBlock(101, "h101", Coinbase(3_000, 101));
        var redeem = Redeem(mint, [DdOutput(mint)]);
        _chain.AddBlock(102, "h102", Coinbase(null, 102), redeem); // no bundle: the price from 101 still holds
        await Sync().SyncAsync(1000, default);

        var row = Assert.Single(_store.GetVaultsByOwners([Owner(1)]));
        Assert.Equal(2_500, row.MintPriceMicroUsd);
        Assert.Equal(3_000, row.RedeemPriceMicroUsd);
        Assert.Equal(1_700_000_100, row.MintTime);
        Assert.Equal(1_700_000_102, row.RedeemTime);
        Assert.Equal((101, 3_000L), _store.GetLatestPrice());
        Assert.Empty(_store.GetHeightsMissingPrice(10));
    }

    private static async Task<JsonElement> Body(IResult result)
    {
        var ctx = new DefaultHttpContext { RequestServices = new ServiceCollection().AddLogging().AddOptions().BuildServiceProvider() };
        ctx.Response.Body = new MemoryStream();
        await result.ExecuteAsync(ctx);
        ctx.Response.Body.Position = 0;
        return (await JsonDocument.ParseAsync(ctx.Response.Body)).RootElement.Clone();
    }

    [Fact]
    public async Task ARedeem_SaysWhatItBurned_TheOutputsItSpent_AndItsChange()
    {
        // Two $100 vaults; the first is redeemed with both DigiDollar outputs ($200), so $100 comes back as change.
        var a = Tier0Mint(1);
        var b = Tier0Mint(2);
        _chain.AddBlock(100, "h100", Coinbase(2_500, 100), a, b);
        var redeem = Redeem(a, [DdOutput(a), DdOutput(b)], change: 10_000);
        _chain.AddBlock(101, "h101", Coinbase(null, 101), redeem);
        await Sync().SyncAsync(1000, default);
        var status = new DdIndexStatus();
        status.Update(tip: 101, networkHeight: 101, lastIndexed: 101);
        var config = new DigiDollarConfig { Enabled = true };

        var one = await Body(DdVaultReadHandlers.One(a.GetHash().ToString(), 0, config, _store, new DdMempoolOverlay(Net), status));
        var v = one.GetProperty("vault");
        Assert.Equal(10_000, v.GetProperty("ddBurnedCents").GetInt64());
        Assert.Equal(10_000, v.GetProperty("ddChangeCents").GetInt64());
        var repaid = one.GetProperty("repaid");
        Assert.Equal(20_000, repaid.GetProperty("spentCents").GetInt64());
        Assert.Equal(10_000, repaid.GetProperty("changeCents").GetInt64());
        var spent = repaid.GetProperty("spent").EnumerateArray().Select(o => o.GetProperty("txid").GetString()).ToHashSet();
        Assert.Equal(new HashSet<string?> { a.GetHash().ToString(), b.GetHash().ToString() }, spent);
        Assert.Equal(redeem.GetHash().ToString(), Assert.Single(repaid.GetProperty("change").EnumerateArray()).GetProperty("txid").GetString());

        // The open vault has no repaid block, and the list's redeemed total counts what was burned.
        var open = await Body(DdVaultReadHandlers.One(b.GetHash().ToString(), 0, config, _store, new DdMempoolOverlay(Net), status));
        Assert.Equal(JsonValueKind.Null, open.GetProperty("repaid").ValueKind);
        Assert.Equal(JsonValueKind.Null, open.GetProperty("vault").GetProperty("ddBurnedCents").ValueKind);
        var list = await Body(DdVaultReadHandlers.List(null, null, null, config, _store, new DdMempoolOverlay(Net), status));
        Assert.Equal(10_000, list.GetProperty("totals").GetProperty("redeemed").GetProperty("burnedCents").GetInt64());
    }

    [Fact]
    public async Task AnUnchangedPrice_IsNotRecordedAgain()
    {
        _chain.AddBlock(100, "h100", Coinbase(2_500, 100));
        _chain.AddBlock(101, "h101", Coinbase(2_500, 101));
        await Sync().SyncAsync(1000, default);
        Assert.Equal((100, 2_500L), _store.GetLatestPrice());
    }

    [Fact]
    public async Task AReorg_DropsTheLaterPrices_AndTheRedeemsPrice()
    {
        var mint = Tier0Mint();
        _chain.AddBlock(100, "h100", Coinbase(2_500, 100), mint);
        _chain.AddBlock(101, "h101", Coinbase(3_000, 101), Redeem(mint, [DdOutput(mint)]));
        await Sync().SyncAsync(1000, default);

        _chain.AddBlock(101, "h101b", Coinbase(null, 101));
        await Sync().SyncAsync(1000, default);

        var row = Assert.Single(_store.GetVaultsByOwners([Owner(1)]));
        Assert.Null(row.RedeemTxid);
        Assert.Null(row.RedeemPriceMicroUsd);
        Assert.Equal((100, 2_500L), _store.GetLatestPrice());
    }

    [Fact]
    public async Task Backfill_PricesOlderVaults_FromTheBlockOrJustBelowIt_AndMarksTheRest()
    {
        // Indexed with no prices, as an index built before prices were read.
        var a = Tier0Mint(1);
        var b = Tier0Mint(2);
        _chain.AddBlock(100, "h100", Coinbase(null, 100), a);
        _chain.AddBlock(101, "h101", Coinbase(null, 101));
        _chain.AddBlock(130, "h130", Coinbase(null, 130), b);
        for (var h = 102; h < 130; h++) _chain.AddBlock(h, "h" + h, Coinbase(null, h));
        await Sync().SyncAsync(1000, default);
        Assert.Equal([100, 130], _store.GetHeightsMissingPrice(10));

        // Bundles appear in the chain the backfill reads: one at 99 (a block below a's mint), and one too far below b's.
        _chain.AddBlock(99, "h99", Coinbase(2_400, 99));
        _chain.AddBlock(105, "h105", Coinbase(2_600, 105));
        Assert.Equal(2, await Sync().BackfillPricesAsync(10, default));

        Assert.Equal(2_400, _store.GetVaultsByOwners([Owner(1)]).Single().MintPriceMicroUsd);
        Assert.Equal(0, _store.GetVaultsByOwners([Owner(2)]).Single().MintPriceMicroUsd); // none within 20 blocks
        Assert.Empty(_store.GetHeightsMissingPrice(10));
    }

    [Fact]
    public async Task Backfill_SeedsTheHistoryFromVaultPrices_ThenSamplesAnHourAtATime_NewestFirst()
    {
        // A vault minted at 100 with the price at 99; the chain runs to 500 with one more bundle at 470.
        _chain.AddBlock(100, "h100", Coinbase(null, 100), Tier0Mint(1));
        for (var h = 101; h <= 500; h++) _chain.AddBlock(h, "h" + h, Coinbase(h == 470 ? 2_700 : null, h));
        await Sync().SyncAsync(1000, default);
        _chain.AddBlock(99, "h99", Coinbase(2_400, 99));

        // The vault's price, then the grid at 480 (the 470 bundle is in force) and 240 (none within 20 blocks: a gap).
        Assert.Equal(3, await Sync().BackfillPricesAsync(10, default));
        var prices = _store.GetPricesAt([100, 240, 480]);
        Assert.Equal(2_400, prices[0].MicroUsd);   // seeded from the vault's mint price
        Assert.Equal(2_400, prices[1].MicroUsd);   // still the price in force: 240 had none of its own
        Assert.Equal(2_700, prices[2].MicroUsd);
        Assert.Empty(_store.GetPriceSampleHeightsMissing(DdIndexSync.PriceSampleBlocks, 500, 10)); // the gap isn't searched again
        Assert.Equal(0, await Sync().BackfillPricesAsync(10, default));
    }

    [Fact]
    public void AnIndexFromBeforePrices_GetsTheNewColumns_AndKeepsItsVaults()
    {
        var path = Path.Combine(Path.GetTempPath(), $"dd-old-{Guid.NewGuid():N}.db");
        try
        {
            using (var old = new SqliteConnection($"Data Source={path}"))
            {
                old.Open();
                using var cmd = old.CreateCommand();
                cmd.CommandText = """
                    CREATE TABLE dd_vault (
                      mint_txid TEXT NOT NULL, collateral_vout INTEGER NOT NULL, owner_key BLOB NOT NULL,
                      principal_cents INTEGER NOT NULL, collateral_sats INTEGER NOT NULL, tier INTEGER NOT NULL,
                      unlock_height INTEGER NOT NULL, mint_height INTEGER NOT NULL,
                      redeem_txid TEXT NULL, redeem_height INTEGER NULL, dd_burned_cents INTEGER NULL, dd_change_cents INTEGER NULL,
                      PRIMARY KEY (mint_txid, collateral_vout));
                    INSERT INTO dd_vault VALUES ('ab', 0, x'01', 10000, 2000000000, 0, 500, 100, NULL, NULL, NULL, NULL);
                    PRAGMA user_version = 3;
                    """;
                cmd.ExecuteNonQuery();
            }
            SqliteConnection.ClearAllPools();

            using (var store = new DdIndexStore($"Data Source={path}"))
            {
                var row = store.GetVault("ab", 0)!;
                Assert.Null(row.MintPriceMicroUsd);
                Assert.Equal([100], store.GetHeightsMissingPrice(10));
            }
            SqliteConnection.ClearAllPools();
        }
        finally
        {
            File.Delete(path);
        }
    }

    // ---------- the vault list ----------

    [Fact]
    public async Task TheVaultList_GivesTheMintTimeAndPrices_AndTheLatestPrice()
    {
        var mint = Tier0Mint();
        _chain.AddBlock(100, "h100", Coinbase(2_500, 100), mint);
        _chain.AddBlock(101, "h101", Coinbase(3_000, 101));
        await Sync().SyncAsync(1000, default);
        var status = new DdIndexStatus();
        status.Update(tip: 101, networkHeight: 101, lastIndexed: 101);

        var result = DdVaultReadHandlers.List(null, null, null, new DigiDollarConfig { Enabled = true }, _store, new DdMempoolOverlay(Net), status);
        var services = new ServiceCollection().AddLogging().AddOptions().BuildServiceProvider();
        var ctx = new DefaultHttpContext { RequestServices = services };
        ctx.Response.Body = new MemoryStream();
        await result.ExecuteAsync(ctx);
        ctx.Response.Body.Position = 0;
        using var doc = await JsonDocument.ParseAsync(ctx.Response.Body);
        var body = doc.RootElement;

        Assert.Equal(3_000, body.GetProperty("priceMicroUsd").GetInt64());
        var v = body.GetProperty("vaults")[0];
        Assert.Equal(2_500, v.GetProperty("mintPriceMicroUsd").GetInt64());
        var tier = DigiDollarConsensus.TierByIndex(v.GetProperty("tier").GetInt32())!;
        Assert.Equal(tier.RatioPercent, v.GetProperty("lockRatioPercent").GetInt32());
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(1_700_000_100).UtcDateTime, v.GetProperty("mintTime").GetDateTime());
        Assert.Equal(JsonValueKind.Null, v.GetProperty("redeemPriceMicroUsd").ValueKind);
        Assert.Equal(JsonValueKind.Null, v.GetProperty("redeemTime").ValueKind);
    }

    [Fact]
    public async Task VaultsByOwner_GivesTheWalletTheMintTimeAndPrices()
    {
        var mint = Tier0Mint();
        _chain.AddBlock(100, "h100", Coinbase(2_500, 100), mint);
        _chain.AddBlock(101, "h101", Coinbase(3_000, 101), Redeem(mint, [DdOutput(mint)]));
        await Sync().SyncAsync(1000, default);
        var status = new DdIndexStatus();
        status.Update(tip: 101, networkHeight: 101, lastIndexed: 101);

        var result = DdVaultReadHandlers.ByOwner(new DdVaultsByOwnerRequest([OwnerHex(1)]), new DigiDollarConfig { Enabled = true },
            _store, new DdMempoolOverlay(Net), status);
        var ctx = new DefaultHttpContext { RequestServices = new ServiceCollection().AddLogging().AddOptions().BuildServiceProvider() };
        ctx.Response.Body = new MemoryStream();
        await result.ExecuteAsync(ctx);
        ctx.Response.Body.Position = 0;
        using var doc = await JsonDocument.ParseAsync(ctx.Response.Body);

        var v = doc.RootElement.GetProperty("vaults").GetProperty(OwnerHex(1))[0];
        Assert.Equal("redeemed", v.GetProperty("state").GetString());
        Assert.Equal(2_500, v.GetProperty("mintPriceMicroUsd").GetInt64());
        Assert.Equal(3_000, v.GetProperty("redeemPriceMicroUsd").GetInt64());
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(1_700_000_100).UtcDateTime, v.GetProperty("mintTime").GetDateTime());
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(1_700_000_101).UtcDateTime, v.GetProperty("redeemTime").GetDateTime());
    }
}
