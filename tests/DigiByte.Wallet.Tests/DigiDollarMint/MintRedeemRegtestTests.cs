using System.Text.Json.Nodes;
using DigiByte.Crypto.Addresses;
using DigiByte.Crypto.DigiDollar;
using DigiByte.Crypto.KeyGeneration;
using DigiByte.Wallet.Models;
using DigiByte.Wallet.Services;
using DigiByte.Wallet.Services.DigiDollarMint;
using DigiByte.Wallet.Storage;
using DigiByte.Tests.Shared;
using NBitcoin;
using Xunit.Abstractions;

namespace DigiByte.Wallet.Tests.DigiDollarMint;

/// <summary>
/// T058 (spec 016 SC-001, SC-002, SC-004, SC-005, SC-008): <see cref="DigiDollarMintService"/> against a real DigiByte Core
/// v9.26.7 regtest node through a real <see cref="DigiDollarNodeApiClient"/>. Opt-in: <c>DD_REGTEST=1</c>, the regtest node
/// from <c>docker-compose.yml</c>, and a node API with <c>DIGIDOLLAR_ENABLED=true</c> at <c>DD_NODEAPI_URL</c> (default
/// <c>http://localhost:5260</c>). Skipped (passes trivially) otherwise. Regtest only; every key and phrase is generated for
/// the run and never logged or stored.
/// </summary>
[Trait("Category", "DdRegtest")]
[Collection(RegtestCollection.Name)]
public class MintRedeemRegtestTests(ITestOutputHelper output)
{
    private const string NodeWallet = "dd016-service";

    private static string NodeApiUrl => Environment.GetEnvironmentVariable("DD_NODEAPI_URL") ?? "http://localhost:5260";

    [Fact]
    public async Task A_TheQuoteEqualsEstimateCollateral_ToTheSatoshi_InEveryTier()
    {
        if (!RegtestNode.Enabled) return;
        await using var w = await RegtestWallet.CreateAsync(NodeWallet);

        for (var tier = 0; tier <= 9; tier++)
        {
            await w.WaitForIndexAsync();
            var quote = Assert.IsType<QuoteResult.Quoted>(await w.Service.GetQuoteAsync(10_000, tier)).Quote;
            var rpc = await w.Node.EstimateCollateralAsync(10_000, tier);
            var expected = (long)(rpc["wallet_collateral_dgb"]!.GetValue<decimal>() * 100_000_000m);
            Assert.Equal(expected, quote.CollateralSats);
            output.WriteLine($"tier {tier}: {quote.CollateralSats} sats at height {quote.Height}");
        }
    }

    [Fact]
    public async Task B_MintsInEveryTier_ConfirmAndReadBack_WithBalancesExact()
    {
        if (!RegtestNode.Enabled) return;
        await using var w = await RegtestWallet.CreateAsync(NodeWallet);

        var attempts = new List<MintAttempt>();
        for (var tier = 0; tier <= 9; tier++)
        {
            attempts.Add(await w.MintAsync(10_000, tier));
            output.WriteLine($"tier {tier}: {attempts[^1].Txid}");
        }
        await w.WaitForIndexAsync();

        var list = await w.Service.RefreshVaultsAsync();
        Assert.False(list.Stale);
        Assert.Equal(10, list.Vaults.Count);
        foreach (var a in attempts)
        {
            var v = Assert.Single(list.Vaults, v => v.MintTxid == a.Txid);
            Assert.Equal(VaultState.Open, v.State);
            Assert.Equal(10_000, v.PrincipalCents);
            Assert.Equal(a.CollateralSats, v.CollateralSats);
            Assert.Equal(a.UnlockHeight, v.UnlockHeight);
        }
        Assert.All((await w.SavedAsync()).MintAttempts, a => Assert.Equal(MintAttemptState.Mined, a.State));

        var dashboard = await w.Dd.RefreshAsync();
        Assert.Equal(100_000, dashboard.Balance!.ConfirmedCents);
        var dgb = (await w.Fees.GetFeeUtxosAsync(default)).Sum(u => u.ValueSats);
        Assert.Equal(w.Fees.FundedSats - attempts.Sum(a => a.CollateralSats + a.FeeSats), dgb);
        Assert.Equal(new MintTotals(attempts.Sum(a => a.CollateralSats), 100_000), w.Service.GetTotals());
    }

    [Fact]
    public async Task C_E_RedeemsAtFullHealthAndInAnEmergency_AndABurnRejectIsRequirementChanged()
    {
        if (!RegtestNode.Enabled) return;
        await using var w = await RegtestWallet.CreateAsync(NodeWallet);
        try
        {
            var a = await w.MintAsync(10_000, 0);
            var b = await w.MintAsync(10_000, 0);
            await w.ReceiveDdAsync(5_000); // enough for b's 125% burn on top of its own 100
            var tip = await w.Node.GetBlockCountAsync();
            var unlock = Math.Max(a.UnlockHeight, b.UnlockHeight);
            if (tip < unlock) await w.Dd015.MineAsync(unlock - tip);
            await w.WaitForIndexAsync();
            await w.Service.RefreshVaultsAsync();

            // (c) Full health: the burn is the principal; the collateral returns to an internal-chain script.
            var full = Assert.IsType<RedeemPrepResult.Prepared>(await w.Service.PrepareRedeemAsync(new VaultKey(a.Txid, 0))).Redeem;
            Assert.False(full.Emergency);
            Assert.Equal(10_000, full.BurnCents);
            var sent = Assert.IsType<RedeemResult.Sent>(await w.Service.RedeemAsync(full)).Redeem;
            await w.Dd015.MineAsync(1);
            await w.Dd015.AssertConfirmedAsync(sent.Txid);
            var redeemTx = await w.Dd015.GetTxAsync(sent.Txid);
            Assert.Equal(a.CollateralSats, redeemTx.Outputs[0].Value.Satoshi);
            Assert.Equal(w.Fees.FreshScripts[^2], redeemTx.Outputs[0].ScriptPubKey);
            output.WriteLine($"full redeem {sent.Txid} at health {full.Health}%");

            // b prepared at full health, then health collapses before it is confirmed.
            var stale = Assert.IsType<RedeemPrepResult.Prepared>(await w.Service.PrepareRedeemAsync(new VaultKey(b.Txid, 0))).Redeem;
            var staleNeeds = await w.Api.GetRedeemNeedsAsync(b.Txid, 0, default);
            await w.DropHealthAsync();

            // (e) The node rejects the principal-only burn; the service holds nothing and returns the new burn.
            w.Api.FreezeNextNeeds = staleNeeds;
            var changed = await w.Service.RedeemAsync(stale);
            var newFigures = Assert.IsType<RedeemResult.RequirementChanged>(changed).Redeem;
            Assert.Single(w.Api.RejectedBroadcasts);
            output.WriteLine($"rejected: {w.Api.RejectedBroadcasts[0]}");
            Assert.True(newFigures.Emergency);
            Assert.Equal(12_500, newFigures.BurnCents); // 125% of the principal below 85% health
            var saved = await w.SavedAsync();
            Assert.DoesNotContain(saved.PendingRedeems, r => r.Vault == new VaultKey(b.Txid, 0));
            Assert.DoesNotContain(saved.MintReservedOutpoints(), o => stale.FeeInputs.Any(f => f.Txid == o.Txid && f.Vout == o.Vout));

            // (c) The emergency redeem at the new figures confirms.
            var emergency = Assert.IsType<RedeemResult.Sent>(await w.Service.RedeemAsync(newFigures)).Redeem;
            await w.Dd015.MineAsync(1);
            await w.Dd015.AssertConfirmedAsync(emergency.Txid);
            output.WriteLine($"emergency redeem {emergency.Txid} at health {newFigures.Health}% burning {newFigures.BurnCents}");

            await w.WaitForIndexAsync();
            var list = await w.Service.RefreshVaultsAsync();
            Assert.Equal(VaultState.Redeemed, Assert.Single(list.Vaults, v => v.MintTxid == a.Txid).State);
            Assert.Equal(VaultState.Redeemed, Assert.Single(list.Vaults, v => v.MintTxid == b.Txid).State);
            Assert.Empty((await w.SavedAsync()).PendingRedeems);
        }
        finally
        {
            await w.Node.SetMockOraclePriceAsync(RegtestDd.BasePrice);
            await w.Dd015.MineAsync(1);
        }
    }

    [Fact]
    public async Task D_AMintNeverRelayed_IsExpiredPastItsWindow_AndItsCoinsAreSpendableAgain()
    {
        if (!RegtestNode.Enabled) return;
        await using var w = await RegtestWallet.CreateAsync(NodeWallet);
        await w.WaitForIndexAsync();
        var quote = await w.FundedQuoteAsync(10_000, 0);

        w.Api.SwallowBroadcasts = true; // accepted by "the node", never relayed
        var attempt = Assert.IsType<MintResult.Minted>(await w.Service.MintAsync(quote)).Attempt;
        Assert.NotEmpty((await w.SavedAsync()).MintReservedOutpoints());
        Assert.False((await w.Service.GetQuoteAsync(10_000, 0) as QuoteResult.Quoted)!.Quote.FundsCover);

        var tip = await w.Node.GetBlockCountAsync();
        await w.Dd015.MineAsync(attempt.LastMinableHeight + 1 - tip);
        await w.WaitForIndexAsync();
        var list = await w.Service.RefreshVaultsAsync();

        var v = Assert.Single(list.Vaults, v => v.MintTxid == attempt.Txid);
        Assert.Equal(VaultState.Expired, v.State);
        Assert.Equal(MintExpiredReason.WindowPassed, v.ExpiredReason);
        Assert.Empty((await w.SavedAsync()).MintReservedOutpoints());
        w.Api.SwallowBroadcasts = false;
        await w.WaitForIndexAsync();
        Assert.True((await w.Service.GetQuoteAsync(10_000, 0) as QuoteResult.Quoted)!.Quote.FundsCover);
    }

    [Fact]
    public async Task F_AWalletRestoredFromTheSamePhrase_FindsEveryVault()
    {
        if (!RegtestNode.Enabled) return;
        await using var w = await RegtestWallet.CreateAsync(NodeWallet);
        var minted = new[] { await w.MintAsync(10_000, 0), await w.MintAsync(10_000, 1) };
        await w.WaitForIndexAsync();

        // Same phrase, empty state: a fresh install restoring the wallet. (Coin type 0, Core's mainnet path, is searched on
        // mainnet only; VaultRestoreTests covers it against the fake.)
        await using var restored = await RegtestWallet.CreateAsync(NodeWallet, w.Sessions);
        var list = await restored.Service.RestoreVaultsAsync();

        foreach (var a in minted)
        {
            var v = Assert.Single(list.Vaults, v => v.MintTxid == a.Txid);
            Assert.Equal(a.OwnerIndex, v.OwnerIndex);
            Assert.Equal(VaultState.Open, v.State);
        }
    }

    [Fact]
    public async Task G_AVaultMintedInCoresOwnWallet_IsFoundFromCoresListDescriptors_AsWatchOnly()
    {
        if (!RegtestNode.Enabled) return;
        await using var w = await RegtestWallet.CreateAsync(NodeWallet);

        // A Core user's wallet: Core's own seed, funded from the node wallet, minting with Core's own mintdigidollar.
        var coreWallet = "dd016-core-" + Guid.NewGuid().ToString("N")[..8];
        await w.Node.EnsureWalletAsync(coreWallet);
        var collateral = (await w.Node.EstimateCollateralAsync(10_000, 0))["wallet_collateral_dgb"]!.GetValue<decimal>();
        await w.Node.CallAsync("sendtoaddress", NodeWallet, await w.Node.GetNewAddressAsync(coreWallet), Math.Ceiling(collateral * 1.5m) + 100);
        await w.Dd015.MineAsync(1);
        var mint = await w.Node.MintDigiDollarAsync(coreWallet, 10_000, 0);
        var txid = mint["txid"]!.GetValue<string>();
        await w.Dd015.MineAsync(1);
        await w.Dd015.AssertConfirmedAsync(txid);
        await w.WaitForIndexAsync();

        // What the user pastes: Core's listdescriptors answer, as Core prints it.
        var printed = (await w.Node.CallAsync("listdescriptors", coreWallet))!.ToJsonString();
        output.WriteLine(string.Join("\n", System.Text.RegularExpressions.Regex.Matches(printed, @"""desc"":""(\w+)\(").Select(m => m.Groups[1].Value)));

        var result = await w.Service.AddCoreWatchAsync(printed);

        Assert.Null(result.Problem);
        Assert.Null(result.Unavailable);
        var v = Assert.Single(result.List.CoreVaults, v => v.MintTxid == txid);
        Assert.True(v.WatchOnly);
        Assert.Equal(VaultState.Open, v.State);
        Assert.Equal(10_000, v.PrincipalCents);
        Assert.DoesNotContain(result.List.Vaults, x => x.MintTxid == txid);
        Assert.IsNotType<RedeemPrepResult.Prepared>(await w.Service.PrepareRedeemAsync(v.Key));
        output.WriteLine($"Core vault {txid} found on branch {v.CoreBranch} at index {v.OwnerIndex}");

        // A private paste of the same wallet is refused whole.
        var secret = (await w.Node.CallAsync("listdescriptors", coreWallet, true))!.ToJsonString();
        Assert.Equal(CoreDescriptorProblem.PrivateKey, (await w.Service.AddCoreWatchAsync(secret)).Problem);
    }

    // ------------------------------------------------------------------ plumbing

    /// <summary>One wallet on regtest: a run-time phrase, its own store, the real client, and DGB funded from the node wallet.</summary>
    private sealed class RegtestWallet : IAsyncDisposable
    {
        private RegtestWallet(RegtestNode node, RegtestDd dd, FakeSessionProvider sessions)
        {
            Node = node;
            Dd015 = dd;
            Sessions = sessions;
            Http = new HttpClient { Timeout = TimeSpan.FromSeconds(60) };
            Api = new ControlledApi(new DigiDollarNodeApiClient(Http, NodeApiUrl));
            Store = new DigiDollarStore(new TestMemoryStorage(), new TestAesCrypto());
            Fees = new RegtestFeeSource(node, dd);
            Service = new DigiDollarMintService(sessions, Api, Store, Fees);
            Dd = new DigiDollarService(sessions, Api, Store, Fees, null, Service);
        }

        public RegtestNode Node { get; }
        public RegtestDd Dd015 { get; }
        public FakeSessionProvider Sessions { get; }
        public HttpClient Http { get; }
        public ControlledApi Api { get; }
        public DigiDollarStore Store { get; }
        public RegtestFeeSource Fees { get; }
        public DigiDollarMintService Service { get; }
        public DigiDollarService Dd { get; }

        public static async Task<RegtestWallet> CreateAsync(string nodeWallet, FakeSessionProvider? sessions = null)
        {
            var node = new RegtestNode();
            var dd = new RegtestDd(node, nodeWallet);
            await dd.SetUpAsync();
            return new RegtestWallet(node, dd, sessions ?? FakeSessionProvider.Fresh(network: "regtest"));
        }

        private DigiDollarKeyDerivation Hd => Sessions.Session!.Derivation!;

        public async Task<DigiDollarState> SavedAsync() =>
            (await Store.LoadAsync("w1", DigiDollarStore.DeriveStoreSecret(Hd.StorageKeyMaterial())))!;

        /// <summary>Waits until the node API's DigiDollar index has the node's tip (it indexes in memory after each block).</summary>
        public async Task WaitForIndexAsync()
        {
            var probe = Convert.ToHexString(new Key().PubKey.TaprootInternalKey.ToBytes()).ToLowerInvariant();
            for (var i = 0; i < 240; i++)
            {
                var tip = await Node.GetBlockCountAsync();
                var read = await Api.GetVaultsByOwnerAsync([probe], default);
                if (read.Value is { } v && v.Height >= tip) return;
                await Task.Delay(500);
            }
            throw new Xunit.Sdk.XunitException("the node API's DigiDollar index did not reach the tip");
        }

        /// <summary>A quote the wallet's own confirmed DGB covers, funding it from the node wallet first if needed.</summary>
        public async Task<MintQuote> FundedQuoteAsync(long cents, int tier)
        {
            var quote = Assert.IsType<QuoteResult.Quoted>(await Service.GetQuoteAsync(cents, tier)).Quote;
            if (quote.FundsCover) return quote;
            await Fees.FundAsync(quote.TotalSats + 200_000_000); // mines one block
            await WaitForIndexAsync();
            quote = Assert.IsType<QuoteResult.Quoted>(await Service.GetQuoteAsync(cents, tier)).Quote;
            Assert.True(quote.FundsCover);
            return quote;
        }

        /// <summary>Quote, fund, mint through the service, and mine the mint.</summary>
        public async Task<MintAttempt> MintAsync(long cents, int tier)
        {
            await WaitForIndexAsync();
            var quote = await FundedQuoteAsync(cents, tier);
            var result = await Service.MintAsync(quote);
            var attempt = Assert.IsType<MintResult.Minted>(result).Attempt;
            await Dd015.MineAsync(1);
            await Dd015.AssertConfirmedAsync(attempt.Txid);
            return attempt;
        }

        /// <summary>The node wallet sends DigiDollar to one of this wallet's receive addresses.</summary>
        public async Task ReceiveDdAsync(long cents)
        {
            var address = await Dd.NewReceiveAddressAsync();
            var key = Hd.Derive(DigiDollarChain.Receive, address.Index);
            // The wallet labels regtest addresses with the testnet prefix, as the node API does; Core wants regtest's.
            var forCore = DigiDollarAddressValidator.Encode(key.OutputKey, "regtest");
            await Node.CallAsync("senddigidollar", NodeWallet, forCore, cents);
            await Dd015.MineAsync(1);
        }

        /// <summary>Drops the mock price to Core's lowest and mines until the ERR ratio is ready (health far below 85%).</summary>
        public async Task DropHealthAsync()
        {
            await Node.SetMockOraclePriceAsync(100);
            for (var i = 0; i < 50; i++)
            {
                await Dd015.MineAsync(1);
                if (RegtestDd.Err(await Node.GetProtectionStatusAsync())?["err_ratio_bps"]?.GetValue<int?>() is not null) break;
            }
            await WaitForIndexAsync();
        }

        public ValueTask DisposeAsync()
        {
            Http.Dispose();
            Node.Dispose();
            return ValueTask.CompletedTask;
        }
    }

    /// <summary>
    /// The real client, with two test levers: broadcasts that "succeed" without reaching the node (a mint never relayed), and
    /// one redeem-needs answer served from before the chain moved (so a confirm builds on old figures and meets the node's reject).
    /// </summary>
    private sealed class ControlledApi(IDigiDollarNodeApi inner) : IDigiDollarNodeApi
    {
        public bool SwallowBroadcasts { get; set; }
        public DdRead<RedeemNeeds>? FreezeNextNeeds { get; set; }
        public List<string> RejectedBroadcasts { get; } = [];

        public Task<NetworkHealth> GetHealthAsync(CancellationToken ct) => inner.GetHealthAsync(ct);

        public Task<IReadOnlyDictionary<string, IReadOnlyList<DigiDollarUtxo>>> GetUtxosAsync(
            IReadOnlyCollection<string> addresses, int minConf, CancellationToken ct) => inner.GetUtxosAsync(addresses, minConf, ct);

        public Task<DdHistoryResult> GetHistoryAsync(IReadOnlyCollection<string> addresses, int limit, string? cursor, CancellationToken ct) =>
            inner.GetHistoryAsync(addresses, limit, cursor, ct);

        public Task<DdTxStatusResult> GetTxStatusAsync(string txid, CancellationToken ct) => inner.GetTxStatusAsync(txid, ct);

        public async Task<string> BroadcastAsync(string rawTxHex, CancellationToken ct)
        {
            if (SwallowBroadcasts) return Transaction.Parse(rawTxHex, RegtestDd.Net).GetHash().ToString();
            try { return await inner.BroadcastAsync(rawTxHex, ct); }
            catch (DdApiException ex)
            {
                RejectedBroadcasts.Add(ex.Code);
                throw;
            }
        }

        public Task<DdRead<DigiByte.Crypto.DigiDollar.Models.CollateralEstimate>> GetCollateralEstimateAsync(long amountCents, int tier, CancellationToken ct) =>
            inner.GetCollateralEstimateAsync(amountCents, tier, ct);

        public Task<DdRead<VaultsByOwner>> GetVaultsByOwnerAsync(IReadOnlyList<string> ownerKeys, CancellationToken ct) =>
            inner.GetVaultsByOwnerAsync(ownerKeys, ct);

        public Task<DdRead<RedeemNeeds>> GetRedeemNeedsAsync(string txid, int vout, CancellationToken ct)
        {
            if (FreezeNextNeeds is { } frozen)
            {
                FreezeNextNeeds = null;
                return Task.FromResult(frozen);
            }
            return inner.GetRedeemNeedsAsync(txid, vout, ct);
        }
    }

    /// <summary>
    /// The wallet's DGB on regtest: keys made in memory for the run, coins read from the node's UTXO set with
    /// <c>scantxoutset</c>. Change and internal scripts are new keys the source remembers, so their coins come back as fee coins.
    /// </summary>
    private sealed class RegtestFeeSource(RegtestNode node, RegtestDd dd) : IDdFeeSource
    {
        private readonly Dictionary<Script, Key> _keys = [];
        private readonly Key _change = new();

        public long FundedSats { get; private set; }
        public List<Script> FreshScripts { get; } = [];

        private Key Remember(Key key)
        {
            _keys[key.PubKey.WitHash.ScriptPubKey] = key;
            return key;
        }

        public async Task FundAsync(long sats)
        {
            var (_, key) = await dd.FundAsync(sats); // mines one block
            Remember(key);
            FundedSats += sats;
        }

        public async Task<IReadOnlyList<DdFeeUtxo>> GetFeeUtxosAsync(CancellationToken ct)
        {
            Remember(_change);
            var descriptors = new JsonArray();
            foreach (var script in _keys.Keys) descriptors.Add($"addr({script.GetDestinationAddress(RegtestDd.Net)})");
            var scan = (await node.CallAsync("scantxoutset", null, "start", descriptors))!;
            var tip = scan["height"]!.GetValue<int>();
            var coins = new List<DdFeeUtxo>();
            foreach (var u in scan["unspents"]!.AsArray())
            {
                var script = Script.FromHex(u!["scriptPubKey"]!.GetValue<string>());
                var sats = (long)(u["amount"]!.GetValue<decimal>() * 100_000_000m);
                coins.Add(new DdFeeUtxo(u["txid"]!.GetValue<string>(), u["vout"]!.GetValue<uint>(), sats,
                    tip - u["height"]!.GetValue<int>() + 1, _keys[script]));
            }
            return coins;
        }

        public Task<Script> GetDgbChangeScriptAsync(CancellationToken ct) => Task.FromResult(Remember(_change).PubKey.WitHash.ScriptPubKey);

        public Task MarkDgbChangeUsedAsync() => Task.CompletedTask;

        public Task<IReadOnlyList<Script>> GetFreshInternalScriptsAsync(int count, CancellationToken ct)
        {
            var list = Enumerable.Range(0, count).Select(_ => Remember(new Key()).PubKey.WitHash.ScriptPubKey).ToList();
            FreshScripts.AddRange(list);
            return Task.FromResult<IReadOnlyList<Script>>(list);
        }
    }
}
