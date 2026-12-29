using System.Diagnostics;
using System.Text.Json;
using DigiByte.Crypto.DigiDollar;
using DigiByte.Crypto.DigiDollar.Models;
using DigiByte.NodeApi.DigiDollar;
using DigiByte.NodeApi.RpcClient;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using NBitcoin;
using static DigiByte.NodeApi.Tests.DdVaultTestTx;

namespace DigiByte.NodeApi.Tests;

/// <summary>Spec 015 T040/T041: vaults-by-owner and redeem-needs (contracts/vaults-by-owner.md, contracts/vault-redeem-needs.md).</summary>
public class DdVaultReadHandlersTests : IDisposable
{
    private const int Tip = 1000;

    private readonly DdIndexStore _store = DdIndexStore.InMemory();
    private readonly DdMempoolOverlay _mempool = new(Net);
    private readonly DdIndexStatus _status = new();
    private readonly FakeChainSource _chain = new();
    private DigiDollarConfig _config = new() { Enabled = true };

    public DdVaultReadHandlersTests() => _status.Update(tip: Tip, networkHeight: Tip, lastIndexed: Tip);

    public void Dispose() => _store.Dispose();

    // ---------- helpers ----------

    private static uint256 TxidOf(int salt) => uint256.Parse(DdTestTx.Txid(0x10_0000 + salt));

    /// <summary>A vault's facts, built directly (no taproot maths) so large stores stay quick to fill.</summary>
    private static VaultFacts Vault(int ownerSeed, int unlock, int salt, long cents = 10_000, int tier = 0) =>
        new(TxidOf(salt), new OutPoint(TxidOf(salt), 0), 2_000_000_000, cents, tier, unlock, OwnerHex(ownerSeed),
            new DdOutputRef(1, new string('a', 64), cents), DdNet);

    private static RedeemFacts RedeemOf(VaultFacts v, int salt) =>
        new(TxidOf(0x8000 + salt), v.CollateralOutpoint, v.PrincipalCents, 0, v.CollateralSats, (uint)v.UnlockHeight);

    private void Mined(int height, params VaultFacts[] mints) =>
        _store.ApplyBlock(height, "h" + height, 1_700_000_000 + height, [], new DdVaultChanges(mints, []));

    private void RedeemMined(int height, params RedeemFacts[] redeems) =>
        _store.ApplyBlock(height, "h" + height, 1_700_000_000 + height, [], new DdVaultChanges([], redeems));

    private static async Task<(int Status, JsonElement Body)> Exec(IResult result)
    {
        var services = new ServiceCollection().AddLogging().AddOptions().BuildServiceProvider();
        var ctx = new DefaultHttpContext { RequestServices = services };
        ctx.Response.Body = new MemoryStream();
        await result.ExecuteAsync(ctx);
        ctx.Response.Body.Position = 0;
        using var doc = await JsonDocument.ParseAsync(ctx.Response.Body);
        return (ctx.Response.StatusCode, doc.RootElement.Clone());
    }

    private Task<(int Status, JsonElement Body)> ByOwner(params string[]? keys) =>
        Exec(DdVaultReadHandlers.ByOwner(keys is null ? null : new DdVaultsByOwnerRequest(keys), _config, _store, _mempool, _status));

    private async Task<(int Status, JsonElement Body)> Needs(string txid, int vout = 0) =>
        await Exec(await DdVaultReadHandlers.RedeemNeeds(txid, vout, _config, _store, _mempool, _status, _chain, default));

    private Task<(int Status, JsonElement Body)> Needs(VaultFacts v) => Needs(v.MintTxid.ToString());

    private static JsonElement Only(JsonElement body, string key) => Assert.Single(body.GetProperty("vaults").GetProperty(key).EnumerateArray());

    private static string State(JsonElement vault) => vault.GetProperty("state").GetString()!;

    // ---------- vaults by owner: requests and readiness ----------

    [Fact]
    public async Task TwoHundredKeys_Answer200_AndTwoHundredOne_Answer413()
    {
        var keys = Enumerable.Range(1, 201).Select(OwnerHex).ToArray();
        Assert.Equal(200, (await ByOwner(keys[..200])).Status);

        var (status, body) = await ByOwner(keys);
        Assert.Equal(413, status);
        Assert.Equal("too_many_keys", body.GetProperty("error").GetString());
    }

    [Fact]
    public async Task MissingOrEmptyKeys_Answer400InvalidRequest()
    {
        Assert.Equal("invalid_request", (await ByOwner(null)).Body.GetProperty("error").GetString());
        var (status, body) = await ByOwner();
        Assert.Equal(400, status);
        Assert.Equal("invalid_request", body.GetProperty("error").GetString());
    }

    [Fact]
    public async Task BadKeys_Answer400_ListingTheBadEntries()
    {
        var notAPoint = new string('f', 64); // above the field prime: not an x-only key
        var (status, body) = await ByOwner(OwnerHex(1), "zz", notAPoint);

        Assert.Equal(400, status);
        Assert.Equal("invalid_owner_key", body.GetProperty("error").GetString());
        Assert.Equal(["zz", notAPoint], body.GetProperty("detail").EnumerateArray().Select(e => e.GetString()!).ToArray());
    }

    [Fact]
    public async Task IndexBehind_NodeNotSynced_AndDisabled_Answer503()
    {
        _status.Update(Tip, Tip, Tip - 7);
        var (status, body) = await ByOwner(OwnerHex(1));
        Assert.Equal(503, status);
        Assert.Equal("indexer_behind", body.GetProperty("error").GetString());
        Assert.Equal(7, body.GetProperty("detail").GetProperty("lagBlocks").GetInt32());

        _status.Update(Tip, Tip + 7, Tip);
        (status, body) = await ByOwner(OwnerHex(1));
        Assert.Equal(503, status);
        Assert.Equal("node_not_synced", body.GetProperty("error").GetString());

        _status.Update(Tip, Tip, Tip);
        _config = new DigiDollarConfig { Enabled = false };
        (status, body) = await ByOwner(OwnerHex(1));
        Assert.Equal(503, status);
        Assert.Equal("digidollar_disabled", body.GetProperty("error").GetString());
    }

    [Fact]
    public async Task NoStatusYet_IsIndexerBehind()
    {
        var fresh = new DdIndexStatus();
        var (status, body) = await Exec(DdVaultReadHandlers.ByOwner(new([OwnerHex(1)]), _config, _store, _mempool, fresh));
        Assert.Equal(503, status);
        Assert.Equal("indexer_behind", body.GetProperty("error").GetString());
    }

    [Fact]
    public async Task EveryAskedKeyIsPresent_AndOthersNeverAppear()
    {
        Mined(900, Vault(1, 1100, 1), Vault(3, 1100, 3));
        _mempool.SetVaults([Vault(4, 1300, 4)], []);

        var (status, body) = await ByOwner(OwnerHex(1), OwnerHex(2), OwnerHex(1).ToUpperInvariant());

        Assert.Equal(200, status);
        Assert.Equal(Tip, body.GetProperty("height").GetInt32());
        var vaults = body.GetProperty("vaults");
        Assert.Equal([OwnerHex(1), OwnerHex(2)], vaults.EnumerateObject().Select(p => p.Name).ToArray()); // duplicates removed
        Assert.Single(vaults.GetProperty(OwnerHex(1)).EnumerateArray());
        Assert.Empty(vaults.GetProperty(OwnerHex(2)).EnumerateArray());
        Assert.DoesNotContain(TxidOf(3).ToString(), body.GetRawText());
        Assert.DoesNotContain(TxidOf(4).ToString(), body.GetRawText());
    }

    // ---------- vaults by owner: states (research R14) ----------

    [Fact]
    public async Task AMinedVault_IsOpenBeforeUnlock_WithBlocksToUnlock()
    {
        var v = Vault(1, 1100, 1);
        Mined(850, v);

        var vault = Only((await ByOwner(OwnerHex(1))).Body, OwnerHex(1));
        Assert.Equal("open", State(vault));
        Assert.Equal(100, vault.GetProperty("blocksToUnlock").GetInt32());
        Assert.Equal(850, vault.GetProperty("mintHeight").GetInt32());
        Assert.Equal(v.MintTxid.ToString(), vault.GetProperty("mintTxid").GetString());
        Assert.Equal(0, vault.GetProperty("collateralVout").GetInt32());
        Assert.Equal(2_000_000_000, vault.GetProperty("collateralSats").GetInt64());
        Assert.Equal(10_000, vault.GetProperty("principalCents").GetInt64());
        Assert.Equal(0, vault.GetProperty("tier").GetInt32());
        Assert.Equal(1100, vault.GetProperty("unlockHeight").GetInt32());
        Assert.Equal(JsonValueKind.Null, vault.GetProperty("redeemTxid").ValueKind);
        Assert.Equal(JsonValueKind.Null, vault.GetProperty("pendingRedeemTxid").ValueKind);
    }

    [Fact]
    public async Task AtTheUnlockHeight_TheVaultIsUnlockable()
    {
        Mined(700, Vault(1, Tip, 1));
        var vault = Only((await ByOwner(OwnerHex(1))).Body, OwnerHex(1));
        Assert.Equal("unlockable", State(vault));
        Assert.Equal(0, vault.GetProperty("blocksToUnlock").GetInt32());
    }

    [Fact]
    public async Task AMinedRedeem_MakesItRedeemed()
    {
        var v = Vault(1, 990, 1);
        Mined(700, v);
        var r = RedeemOf(v, 1);
        RedeemMined(995, r);

        var vault = Only((await ByOwner(OwnerHex(1))).Body, OwnerHex(1));
        Assert.Equal("redeemed", State(vault));
        Assert.Equal(r.RedeemTxid.ToString(), vault.GetProperty("redeemTxid").GetString());
        Assert.Equal(995, vault.GetProperty("redeemHeight").GetInt32());
    }

    [Fact]
    public async Task ARedeemInTheMempool_SetsPendingRedeemTxid()
    {
        var v = Vault(1, 990, 1);
        Mined(700, v);
        var r = RedeemOf(v, 1);
        _mempool.SetVaults([], [r]);

        var vault = Only((await ByOwner(OwnerHex(1))).Body, OwnerHex(1));
        Assert.Equal("unlockable", State(vault));
        Assert.Equal(r.RedeemTxid.ToString(), vault.GetProperty("pendingRedeemTxid").GetString());
    }

    [Fact]
    public async Task AMintInTheMempool_IsPending_WithNoMintHeight()
    {
        _mempool.SetVaults([Vault(1, 1300, 1)], []); // last mintable 1060 > tip

        var vault = Only((await ByOwner(OwnerHex(1))).Body, OwnerHex(1));
        Assert.Equal("pending", State(vault));
        Assert.Equal(JsonValueKind.Null, vault.GetProperty("mintHeight").ValueKind);
        Assert.Equal(300, vault.GetProperty("blocksToUnlock").GetInt32());
    }

    [Fact]
    public async Task AnUnminedMintPastItsLastMintableHeight_IsExpired_InOrOutOfTheMempool()
    {
        var stillThere = Vault(1, 1200, 1); // last mintable 960 <= tip
        _mempool.SetVaults([stillThere], []);
        Assert.Equal("expired", State(Only((await ByOwner(OwnerHex(1))).Body, OwnerHex(1))));

        _mempool.SetVaults([], []); // dropped from the mempool, still remembered as seen
        var vault = Only((await ByOwner(OwnerHex(1))).Body, OwnerHex(1));
        Assert.Equal("expired", State(vault));
        Assert.Equal(JsonValueKind.Null, vault.GetProperty("mintHeight").ValueKind);
    }

    [Fact]
    public async Task ADroppedMintThatCouldStillBeMined_IsNotShown_AndAMinedOneIsNotDoubled()
    {
        var dropped = Vault(1, 1300, 1);
        _mempool.SetVaults([dropped], []);
        _mempool.SetVaults([], []);
        Assert.Empty((await ByOwner(OwnerHex(1))).Body.GetProperty("vaults").GetProperty(OwnerHex(1)).EnumerateArray());

        var mined = Vault(2, 1100, 2);
        _mempool.SetVaults([mined], []); // seen in the mempool, then mined
        Mined(850, mined);
        Assert.Equal("open", State(Only((await ByOwner(OwnerHex(2))).Body, OwnerHex(2))));
    }

    [Fact]
    public void SeenMints_AreForgottenAHundredBlocksAfterTheirLastMintableHeight()
    {
        var v = Vault(1, 1200, 1); // last mintable 960
        _mempool.SetVaults([v], []);
        _mempool.PruneSeenMints(1060);
        Assert.Single(_mempool.SeenMints);
        _mempool.PruneSeenMints(1061);
        Assert.Empty(_mempool.SeenMints);
    }

    [Fact]
    public async Task TwoHundredKeys_AgainstTenThousandVaults_AnswerUnderOneSecond()
    {
        var salt = 0;
        for (var block = 0; block < 10; block++)
        {
            var mints = new List<VaultFacts>();
            for (var i = 0; i < 1000; i++, salt++) mints.Add(Vault(1 + salt % 200, 1100 + salt % 50, salt));
            Mined(800 + block, mints.ToArray());
        }
        var keys = Enumerable.Range(1, 200).Select(OwnerHex).ToArray();
        await ByOwner(keys); // warm-up (JIT, statement cache)

        var sw = Stopwatch.StartNew();
        var (status, body) = await ByOwner(keys);
        sw.Stop();

        Assert.Equal(200, status);
        Assert.Equal(10_000, body.GetProperty("vaults").EnumerateObject().Sum(p => p.Value.GetArrayLength()));
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(1), $"took {sw.ElapsedMilliseconds} ms");
    }

    // ---------- vault list (every vault on chain) ----------

    private Task<(int Status, JsonElement Body)> List(string? state = null, int? page = null, int? pageSize = null) =>
        Exec(DdVaultReadHandlers.List(state, page, pageSize, _config, _store, _mempool, _status));

    private static string[] Txids(JsonElement body) =>
        body.GetProperty("vaults").EnumerateArray().Select(v => v.GetProperty("mintTxid").GetString()!).ToArray();

    /// <summary>Three open, two unlockable and one redeemed vault, minted at heights 901..906.</summary>
    private VaultFacts[] SixVaults()
    {
        var v = new[]
        {
            Vault(1, 1100, 1), Vault(2, 1000, 2, cents: 20_000), Vault(1, 1200, 3, tier: 1),
            Vault(3, 990, 4), Vault(4, 1500, 5), Vault(2, 950, 6, cents: 30_000),
        };
        for (var i = 0; i < v.Length; i++) Mined(901 + i, v[i]);
        RedeemMined(907, RedeemOf(v[5], 6));
        return v;
    }

    [Fact]
    public async Task List_NewestMintFirst_PagedWithTotalsPerState()
    {
        var v = SixVaults();

        var (status, body) = await List(pageSize: 4);
        Assert.Equal(200, status);
        Assert.Equal(Tip, body.GetProperty("height").GetInt32());
        Assert.Equal(6, body.GetProperty("total").GetInt32());
        Assert.Equal(JsonValueKind.Null, body.GetProperty("state").ValueKind);
        Assert.Equal([v[5], v[4], v[3], v[2]], Txids(body).Select(t => v.Single(x => x.MintTxid.ToString() == t)));

        var totals = body.GetProperty("totals");
        Assert.Equal(3, totals.GetProperty("open").GetProperty("count").GetInt32());
        Assert.Equal(2, totals.GetProperty("unlockable").GetProperty("count").GetInt32());
        Assert.Equal(1, totals.GetProperty("redeemed").GetProperty("count").GetInt32());
        Assert.Equal(30_000, totals.GetProperty("redeemed").GetProperty("principalCents").GetInt64());
        Assert.Equal(3 * 2_000_000_000L, totals.GetProperty("open").GetProperty("collateralSats").GetInt64());

        (_, body) = await List(page: 2, pageSize: 4);
        Assert.Equal([v[1].MintTxid.ToString(), v[0].MintTxid.ToString()], Txids(body));
        Assert.Equal(2, body.GetProperty("page").GetInt32());

        (status, body) = await List(page: 3, pageSize: 4);
        Assert.Equal(200, status);
        Assert.Empty(Txids(body));
    }

    [Fact]
    public async Task List_FiltersByState_AndKnowsTheStatusPageWords()
    {
        var v = SixVaults();

        var (_, open) = await List("open");
        Assert.Equal(new[] { v[4], v[2], v[0] }.Select(x => x.MintTxid.ToString()), Txids(open));
        Assert.Equal(3, open.GetProperty("total").GetInt32());
        Assert.All(open.GetProperty("vaults").EnumerateArray(), e => Assert.Equal("open", State(e)));
        Assert.Equal(Txids(open), Txids((await List("locked")).Body));

        var (_, ready) = await List("ready");
        Assert.Equal("unlockable", ready.GetProperty("state").GetString());
        Assert.Equal(new[] { v[3], v[1] }.Select(x => x.MintTxid.ToString()), Txids(ready));
        Assert.All(ready.GetProperty("vaults").EnumerateArray(), e => Assert.Equal(0, e.GetProperty("blocksToUnlock").GetInt32()));

        var (_, redeemed) = await List("REDEEMED");
        var only = Assert.Single(redeemed.GetProperty("vaults").EnumerateArray());
        Assert.Equal("redeemed", State(only));
        Assert.Equal(RedeemOf(v[5], 6).RedeemTxid.ToString(), only.GetProperty("redeemTxid").GetString());
        Assert.Equal(907, only.GetProperty("redeemHeight").GetInt32());
    }

    [Fact]
    public async Task List_ReadsLikeByOwner_ForTheSameVault()
    {
        SixVaults();
        var (_, mine) = await ByOwner(OwnerHex(2));
        var (_, all) = await List();
        foreach (var e in mine.GetProperty("vaults").GetProperty(OwnerHex(2)).EnumerateArray())
        {
            var listed = all.GetProperty("vaults").EnumerateArray()
                .Single(x => x.GetProperty("mintTxid").GetString() == e.GetProperty("mintTxid").GetString());
            foreach (var name in new[] { "state", "principalCents", "collateralSats", "tier", "unlockHeight", "mintHeight", "blocksToUnlock" })
                Assert.Equal(e.GetProperty(name).ToString(), listed.GetProperty(name).ToString());
        }
        Assert.Equal(2, mine.GetProperty("vaults").GetProperty(OwnerHex(2)).GetArrayLength());
    }

    [Fact]
    public async Task List_GivesLockPeriod_AndPendingRedeems()
    {
        var v = SixVaults();
        _mempool.SetVaults([], [RedeemOf(v[3], 4)]);

        var (_, body) = await List();
        var byTxid = body.GetProperty("vaults").EnumerateArray().ToDictionary(e => e.GetProperty("mintTxid").GetString()!);
        Assert.Equal(240, byTxid[v[0].MintTxid.ToString()].GetProperty("lockBlocks").GetInt32());
        Assert.Equal(172_800, byTxid[v[2].MintTxid.ToString()].GetProperty("lockBlocks").GetInt32());
        Assert.Equal(RedeemOf(v[3], 4).RedeemTxid.ToString(), byTxid[v[3].MintTxid.ToString()].GetProperty("pendingRedeemTxid").GetString());
        Assert.Equal(JsonValueKind.Null, byTxid[v[0].MintTxid.ToString()].GetProperty("pendingRedeemTxid").ValueKind);
    }

    [Fact]
    public async Task List_NeverCarriesAnOwnerKey()
    {
        SixVaults();
        _mempool.SetVaults([Vault(9, 1300, 9)], []);
        var (_, body) = await List(pageSize: 100);
        var json = body.GetRawText();

        foreach (var seed in new[] { 1, 2, 3, 4, 9 })
        {
            Assert.DoesNotContain(OwnerHex(seed), json, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(Convert.ToBase64String(Convert.FromHexString(OwnerHex(seed))), json);
        }
        Assert.DoesNotContain("owner", json, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(6, body.GetProperty("vaults").GetArrayLength()); // mined vaults only: the mempool mint isn't listed
    }

    [Fact]
    public async Task List_CapsThePageSize_AndRejectsBadPagesAndStates()
    {
        for (var i = 0; i < 120; i++) Mined(800 + i, Vault(1, 1100, 200 + i));

        var (status, body) = await List(pageSize: 500);
        Assert.Equal(200, status);
        Assert.Equal(DdVaultReadHandlers.MaxListPageSize, body.GetProperty("pageSize").GetInt32());
        Assert.Equal(100, body.GetProperty("vaults").GetArrayLength());
        Assert.Equal(DdVaultReadHandlers.DefaultListPageSize, (await List()).Body.GetProperty("vaults").GetArrayLength());

        Assert.Equal("invalid_request", (await List(page: 0)).Body.GetProperty("error").GetString());
        Assert.Equal(400, (await List(pageSize: 0)).Status);
        (status, body) = await List("expired");
        Assert.Equal(400, status);
        Assert.Equal("invalid_state", body.GetProperty("error").GetString());
    }

    private Task<(int Status, JsonElement Body)> ListBy(string? sort = null, string? q = null, string? state = null) =>
        Exec(DdVaultReadHandlers.List(state, null, null, _config, _store, _mempool, _status, sort, q));

    [Fact]
    public async Task List_SortsByLargest_AndBySoonestUnlock()
    {
        var v = SixVaults();

        var (status, body) = await ListBy("largest");
        Assert.Equal(200, status);
        Assert.Equal("largest", body.GetProperty("sort").GetString());
        var cents = body.GetProperty("vaults").EnumerateArray().Select(e => e.GetProperty("principalCents").GetInt64()).ToArray();
        Assert.Equal(cents.OrderByDescending(c => c), cents);
        Assert.Equal(v[5].MintTxid.ToString(), Txids(body)[0]); // $300

        (_, body) = await ListBy("unlocking", state: "open");
        Assert.Equal(new[] { v[0], v[2], v[4] }.Select(x => x.MintTxid.ToString()), Txids(body)); // unlocks 1100, 1200, 1500
        Assert.Equal("newest", (await ListBy()).Body.GetProperty("sort").GetString());
        Assert.Equal("invalid_sort", (await ListBy("oldest")).Body.GetProperty("error").GetString());
    }

    [Fact]
    public async Task List_FindsAVaultByItsMintTxid_PrefixOrOutpoint()
    {
        var v = SixVaults();
        var txid = v[2].MintTxid.ToString();

        var (status, body) = await ListBy(q: txid[..10].ToUpperInvariant());
        Assert.Equal(200, status);
        Assert.Contains(txid, Txids(body));
        Assert.All(Txids(body), t => Assert.StartsWith(txid[..10], t));
        Assert.Equal(Txids(body).Length, body.GetProperty("total").GetInt32());
        Assert.Equal(6, body.GetProperty("totals").EnumerateObject().Sum(t => t.Value.GetProperty("count").GetInt32())); // totals stay whole

        (_, body) = await ListBy(q: $"{txid}:0");
        Assert.Equal([txid], Txids(body));
        Assert.Equal($"{txid}:0", body.GetProperty("q").GetString());
        Assert.Empty(Txids((await ListBy(q: $"{txid}:1")).Body));
        Assert.Empty(Txids((await ListBy(q: txid, state: "redeemed")).Body));

        foreach (var bad in new[] { "abc", "not-hex-at-all", txid[..10] + ":0", new string('g', 64) })
            Assert.Equal("invalid_query", (await ListBy(q: bad)).Body.GetProperty("error").GetString());
    }

    private Task<(int Status, JsonElement Body)> ListOf(string? level = null, int? lockTier = null, string? state = null) =>
        Exec(DdVaultReadHandlers.List(state, null, null, _config, _store, _mempool, _status, null, null, level, lockTier));

    [Fact]
    public async Task List_FiltersByLevel_AndByLock_WithTheirOwnTotal()
    {
        Mined(901, Vault(1, 1100, 1, cents: 49_999));
        Mined(902, Vault(1, 1100, 2, cents: 50_000));
        Mined(903, Vault(1, 990, 3, cents: 99_999, tier: 1));
        Mined(904, Vault(1, 1100, 4, cents: 100_000));
        Mined(905, Vault(1, 1100, 5, cents: 250_000, tier: 1));

        async Task<long[]> Cents(string? level, int? tier = null, string? state = null)
        {
            var (status, body) = await ListOf(level, tier, state);
            Assert.Equal(200, status);
            var cents = body.GetProperty("vaults").EnumerateArray().Select(v => v.GetProperty("principalCents").GetInt64()).ToArray();
            Assert.Equal(cents.Length, body.GetProperty("total").GetInt32());
            return cents;
        }
        Assert.Equal(new long[] { 49_999 }, await Cents("bronze"));
        Assert.Equal(new long[] { 99_999, 50_000 }, await Cents("Silver"));
        Assert.Equal(new long[] { 100_000 }, await Cents("gold"));
        Assert.Equal(new long[] { 250_000 }, await Cents("obsidian"));
        Assert.Equal(new long[] { 250_000, 99_999 }, await Cents(null, 1));
        Assert.Equal(new long[] { 99_999 }, await Cents("silver", 1));
        Assert.Equal(new long[] { 99_999 }, await Cents("silver", null, "ready"));
        Assert.Empty(await Cents("gold", 1));

        var (_, said) = await ListOf("silver", 1);
        Assert.Equal("silver", said.GetProperty("level").GetString());
        Assert.Equal(1, said.GetProperty("lock").GetInt32());
        Assert.Equal("invalid_level", (await ListOf("platinum")).Body.GetProperty("error").GetString());
        Assert.Equal("invalid_lock", (await ListOf(lockTier: 10)).Body.GetProperty("error").GetString());
        Assert.Equal(400, (await ListOf(lockTier: -1)).Status);
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData(null, "largest")]
    [InlineData("open", "unlocking")]
    public async Task Neighbours_WalkTheListInItsOwnOrder(string? state, string? sort)
    {
        SixVaults();
        var listed = Txids((await ListBy(sort, state: state)).Body);

        for (var i = 0; i < listed.Length; i++)
        {
            var (status, n) = await Exec(DdVaultReadHandlers.Neighbours(listed[i], 0, _config, _store, _status, state, sort));
            Assert.Equal(200, status);
            Assert.Equal(i + 1, n.GetProperty("place").GetInt32());
            Assert.Equal(listed.Length, n.GetProperty("total").GetInt32());
            static string? Txid(JsonElement e) => e.ValueKind == JsonValueKind.Null ? null : e.GetProperty("mintTxid").GetString();
            Assert.Equal(i == 0 ? null : listed[i - 1], Txid(n.GetProperty("before")));
            Assert.Equal(i == listed.Length - 1 ? null : listed[i + 1], Txid(n.GetProperty("after")));
        }
    }

    [Fact]
    public async Task Neighbours_OfAVaultOutsideTheList_HaveNoPlace_AndBadAsksAreRefused()
    {
        var v = SixVaults();
        var redeemed = v[5].MintTxid.ToString();
        var (status, body) = await Exec(DdVaultReadHandlers.Neighbours(redeemed, 0, _config, _store, _status, "open"));
        Assert.Equal(200, status);
        Assert.Equal(JsonValueKind.Null, body.GetProperty("place").ValueKind);
        Assert.Equal(JsonValueKind.Null, body.GetProperty("before").ValueKind);

        Assert.Equal(400, (await Exec(DdVaultReadHandlers.Neighbours("xyz", 0, _config, _store, _status))).Status);
        Assert.Equal(400, (await Exec(DdVaultReadHandlers.Neighbours(redeemed, 0, _config, _store, _status, level: "tin"))).Status);
        Assert.Equal(503, (await Exec(DdVaultReadHandlers.Neighbours(redeemed, 0, _config, _store, new DdIndexStatus()))).Status);
    }

    [Fact]
    public async Task One_GivesAVaultAsTheListDoes_Or404()
    {
        var v = SixVaults();
        var (status, body) = await Exec(DdVaultReadHandlers.One(v[2].MintTxid.ToString().ToUpperInvariant(), 0, _config, _store, _mempool, _status));
        Assert.Equal(200, status);
        var one = body.GetProperty("vault");
        var listed = (await List()).Body.GetProperty("vaults").EnumerateArray().Single(e => e.GetProperty("mintTxid").GetString() == v[2].MintTxid.ToString());
        Assert.Equal(listed.GetRawText(), one.GetRawText());
        Assert.DoesNotContain("owner", body.GetRawText(), StringComparison.OrdinalIgnoreCase);

        Assert.Equal(404, (await Exec(DdVaultReadHandlers.One(v[2].MintTxid.ToString(), 1, _config, _store, _mempool, _status))).Status);
        Assert.Equal(400, (await Exec(DdVaultReadHandlers.One("xyz", 0, _config, _store, _mempool, _status))).Status);
    }

    [Fact]
    public async Task Summary_AddsUpTheVaultsStillHoldingDgb()
    {
        // Open: $100 (1h, unlock 1100), $100 (30d, unlock 1200), $100 (1h, unlock 1500); ready: $200 (unlock 1000), $100 (990);
        // redeemed: $300. Plus a $600 silver and a $3,000 obsidian vault unlocking far beyond 90 days.
        SixVaults();
        Mined(908, Vault(5, Tip + 200 * DdVaultReadHandlers.BlocksPerDay, 7, cents: 60_000, tier: 9));
        Mined(909, Vault(6, Tip + 200 * DdVaultReadHandlers.BlocksPerDay, 8, cents: 300_000, tier: 9));

        var (status, body) = await Exec(DdVaultReadHandlers.Summary(_config, _store, _status));
        Assert.Equal(200, status);
        var o = body.GetProperty("outstanding");
        Assert.Equal(7, o.GetProperty("count").GetInt32());
        Assert.Equal(10_000 * 3 + 20_000 + 10_000 + 60_000 + 300_000, o.GetProperty("principalCents").GetInt64());

        var ready = body.GetProperty("ready");
        Assert.Equal(2, ready.GetProperty("count").GetInt32());
        Assert.Equal(30_000, ready.GetProperty("principalCents").GetInt64());

        var windows = body.GetProperty("unlocking").EnumerateArray().ToArray();
        Assert.Equal([7, 30, 90], windows.Select(w => w.GetProperty("days").GetInt32()));
        Assert.All(windows, w => Assert.Equal(3, w.GetProperty("count").GetInt32())); // all three open ones unlock within a day

        var levels = body.GetProperty("byLevel").EnumerateArray().ToDictionary(l => l.GetProperty("level").GetString()!, l => l.GetProperty("count").GetInt32());
        Assert.Equal(new Dictionary<string, int> { ["bronze"] = 5, ["silver"] = 1, ["gold"] = 0, ["obsidian"] = 1 }, levels);

        var locks = body.GetProperty("byLock").EnumerateArray().ToArray();
        Assert.Equal(10, locks.Length);
        Assert.Equal(4, locks.Single(l => l.GetProperty("tier").GetInt32() == 0).GetProperty("count").GetInt32());
        Assert.Equal(240, locks[0].GetProperty("lockBlocks").GetInt32());

        // The schedule counts each week on its own: the three open vaults all unlock in the first one.
        var weeks = body.GetProperty("schedule").EnumerateArray().ToArray();
        Assert.Equal(DdVaultReadHandlers.ScheduleWeeks, weeks.Length);
        Assert.Equal(3, weeks[0].GetProperty("count").GetInt32());
        Assert.All(weeks.Skip(1), w => Assert.Equal(0, w.GetProperty("count").GetInt32()));

        // The history ends at the tip with what is outstanding there, and every mint and redeem falls in its last day.
        var history = body.GetProperty("history").EnumerateArray().ToArray();
        var last = history[^1];
        Assert.Equal(body.GetProperty("height").GetInt32(), last.GetProperty("height").GetInt32());
        Assert.Equal(o.GetProperty("count").GetInt32(), last.GetProperty("count").GetInt32());
        Assert.Equal(o.GetProperty("principalCents").GetInt64(), last.GetProperty("principalCents").GetInt64());
        Assert.Equal(o.GetProperty("collateralSats").GetInt64(), last.GetProperty("collateralSats").GetInt64());
        Assert.Equal(8, last.GetProperty("minted").GetProperty("count").GetInt32());
        Assert.Equal(1, last.GetProperty("redeemed").GetProperty("count").GetInt32());
        Assert.True(history.Length <= DdVaultReadHandlers.HistoryDays + 1);
        Assert.DoesNotContain("mintTxid", body.GetRawText());
    }

    [Fact]
    public async Task Summary_And_One_Answer503_LikeTheList()
    {
        _status.Update(Tip, Tip, Tip - 7);
        Assert.Equal(503, (await Exec(DdVaultReadHandlers.Summary(_config, _store, _status))).Status);
        Assert.Equal(503, (await Exec(DdVaultReadHandlers.One(new string('a', 64), 0, _config, _store, _mempool, _status))).Status);
        _status.Update(Tip, Tip, Tip);
        _config = new DigiDollarConfig { Enabled = false };
        Assert.Equal("digidollar_disabled", (await Exec(DdVaultReadHandlers.Summary(_config, _store, _status))).Body.GetProperty("error").GetString());
    }

    [Fact]
    public async Task List_Answers503_LikeTheOtherVaultReads()
    {
        _status.Update(Tip, Tip, Tip - 7);
        var (status, body) = await List();
        Assert.Equal(503, status);
        Assert.Equal("indexer_behind", body.GetProperty("error").GetString());

        _status.Update(Tip, Tip + 7, Tip);
        (status, body) = await List();
        Assert.Equal(503, status);
        Assert.Equal("node_not_synced", body.GetProperty("error").GetString());

        (status, body) = await Exec(DdVaultReadHandlers.List(null, null, null, _config, _store, _mempool, new DdIndexStatus()));
        Assert.Equal(503, status);
        Assert.Equal("indexer_behind", body.GetProperty("error").GetString());

        _status.Update(Tip, Tip, Tip);
        _config = new DigiDollarConfig { Enabled = false };
        (status, body) = await List();
        Assert.Equal(503, status);
        Assert.Equal("digidollar_disabled", body.GetProperty("error").GetString());
    }

    // ---------- redeem needs ----------

    [Fact]
    public async Task FullHealth_BurnsThePrincipal_AndCanRedeem()
    {
        var v = Vault(1, 990, 1, cents: 50_000);
        Mined(700, v);
        _chain.Protection = new DdProtectionStatus(150, 10_000, 10_000);

        var (status, body) = await Needs(v);
        Assert.Equal(200, status);
        Assert.Equal(Tip, body.GetProperty("height").GetInt32());
        Assert.True(body.GetProperty("canRedeem").GetBoolean());
        Assert.Equal(JsonValueKind.Null, body.GetProperty("reason").ValueKind);
        Assert.Equal(50_000, body.GetProperty("requiredBurnCents").GetInt64());
        Assert.False(body.GetProperty("errActive").GetBoolean());
        Assert.Equal(150, body.GetProperty("health").GetInt32());
        Assert.Equal(10_000, body.GetProperty("requiredBurnPer10000").GetInt64());
    }

    [Fact]
    public async Task Health87_WithRatio8500_BurnsCeilOfPrincipalOverRatio()
    {
        var v = Vault(1, 990, 1, cents: 50_000);
        Mined(700, v);
        _chain.Protection = new DdProtectionStatus(87, 8500, 11_765);

        var body = (await Needs(v)).Body;
        Assert.Equal(58_824, body.GetProperty("requiredBurnCents").GetInt64());
        Assert.True(body.GetProperty("errActive").GetBoolean());
        Assert.Equal(8500, body.GetProperty("errRatioBps").GetInt32());
        Assert.Equal(11_765, body.GetProperty("requiredBurnPer10000").GetInt64());
        Assert.True(body.GetProperty("canRedeem").GetBoolean());
    }

    [Theory]
    [InlineData(97)]
    [InlineData(92)]
    [InlineData(87)]
    [InlineData(50)]
    public async Task AtEachBand_TheBurnMatchesTheWalletsCalculator(int health)
    {
        var v = Vault(1, 990, 1, cents: 12_345);
        Mined(700, v);
        _chain.Protection = new DdProtectionStatus(health, EmergencyBurnCalculator.RatioBps(health), null);

        var body = (await Needs(v)).Body;
        Assert.Equal(EmergencyBurnCalculator.Required(12_345, health), body.GetProperty("requiredBurnCents").GetInt64());
    }

    [Fact]
    public async Task NullRatio_IsErrUnavailable()
    {
        var v = Vault(1, 990, 1);
        Mined(700, v);
        _chain.Protection = new DdProtectionStatus(87, null, null);

        var body = (await Needs(v)).Body;
        Assert.False(body.GetProperty("canRedeem").GetBoolean());
        Assert.Equal("err_unavailable", body.GetProperty("reason").GetString());
        Assert.Equal(JsonValueKind.Null, body.GetProperty("requiredBurnCents").ValueKind);
    }

    [Fact]
    public async Task BeforeUnlock_IsNotUnlocked_WithBlocksToUnlock()
    {
        var v = Vault(1, 1042, 1);
        Mined(800, v);
        _chain.Protection = new DdProtectionStatus(150, 10_000, 10_000);

        var body = (await Needs(v)).Body;
        Assert.False(body.GetProperty("canRedeem").GetBoolean());
        Assert.Equal("not_unlocked", body.GetProperty("reason").GetString());
        Assert.Equal(42, body.GetProperty("blocksToUnlock").GetInt32());
    }

    [Fact]
    public async Task Redeemed_RedeemPending_AndNotMined_AreReasons()
    {
        _chain.Protection = new DdProtectionStatus(150, 10_000, 10_000);
        var redeemed = Vault(1, 990, 1);
        var pending = Vault(2, 990, 2);
        Mined(700, redeemed, pending);
        RedeemMined(995, RedeemOf(redeemed, 1));
        var mempoolMint = Vault(3, 1300, 3);
        _mempool.SetVaults([mempoolMint], [RedeemOf(pending, 2)]);

        Assert.Equal("redeemed", (await Needs(redeemed)).Body.GetProperty("reason").GetString());
        Assert.Equal("redeem_pending", (await Needs(pending)).Body.GetProperty("reason").GetString());
        Assert.Equal("not_mined", (await Needs(mempoolMint)).Body.GetProperty("reason").GetString());
    }

    [Fact]
    public async Task UnknownOutpoint_404_BadTxidOrVout_400_AndNodeFailure_502()
    {
        _chain.Protection = new DdProtectionStatus(150, 10_000, 10_000);
        var (status, body) = await Needs(TxidOf(77).ToString());
        Assert.Equal(404, status);
        Assert.Equal("vault_not_found", body.GetProperty("error").GetString());

        (status, body) = await Needs("xyz");
        Assert.Equal(400, status);
        Assert.Equal("invalid_outpoint", body.GetProperty("error").GetString());
        Assert.Equal(400, (await Needs(TxidOf(77).ToString(), -1)).Status);

        var v = Vault(1, 990, 1);
        Mined(700, v);
        _chain.Protection = null;
        (status, body) = await Needs(v);
        Assert.Equal(502, status);
        Assert.Equal("node_error", body.GetProperty("error").GetString());
    }

    [Fact]
    public async Task RedeemNeeds_Answers503_WhenTheIndexIsBehind()
    {
        _status.Update(Tip, Tip, Tip - 10);
        var (status, body) = await Needs(TxidOf(1).ToString());
        Assert.Equal(503, status);
        Assert.Equal("indexer_behind", body.GetProperty("error").GetString());
    }
}
