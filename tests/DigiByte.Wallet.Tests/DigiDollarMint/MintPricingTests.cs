using System.Net;
using DigiByte.Crypto.DigiDollar;
using DigiByte.Crypto.DigiDollar.Models;
using DigiByte.Wallet.Models;
using DigiByte.Wallet.Services;
using DigiByte.Wallet.Services.DigiDollarMint;
using DigiByte.Web.Services;
using Xunit;

namespace DigiByte.Wallet.Tests.DigiDollarMint;

/// <summary>"How this is priced", the price feed, and which lock the DGB covers.</summary>
public class MintPricingTests
{
    // The node's /api/digidollar/stats on mainnet, 2026-12-09 (trimmed to what the wallet reads).
    private const string ReadyStats = """
        {"health_percentage":191,"oracle_price_micro_usd":2417,"oracle_available":true,"minting_restricted_reason":"none",
         "mint_volatility":{"candidate_height":24704814,"minting_restricted":false,"data_error":"","current_volatility":0.62,"protection_threshold":20},
         "next_block_health":{"candidate_height":24704814,"ready":true,"health_percentage":191,"oracle_price_micro_usd":2417,
           "minting_restricted":false,"rejection_reason":"none","data_error":""}}
        """;

    private const string WaitingStats = """
        {"health_percentage":191,"oracle_price_micro_usd":2402,"minting_restricted_reason":"none",
         "next_block_health":{"candidate_height":24704600,"ready":false,"oracle_price_micro_usd":2402,"minting_restricted":false,
           "data_error":"no valid signed oracle bundle for the candidate block"}}
        """;

    [Fact]
    public void Stats_ReadsThePriceAndThatTheNextBlockIsReady()
    {
        var s = DdOracleStatus.Parse(ReadyStats)!;
        Assert.Equal(2417, s.PriceMicroUsd);
        Assert.Equal(0.002417m, s.PriceUsd);
        Assert.True(s.NextBlockReady);
        Assert.Null(s.DataError);
        Assert.Equal(24704814, s.CandidateHeight);
        Assert.Equal(0.62m, s.VolatilityPercent);
        Assert.Equal(20m, s.VolatilityLimitPercent);
        Assert.Equal(191, s.HealthPercent);
        Assert.False(s.MintingRestricted);
        Assert.Null(s.RestrictedReason);
    }

    [Fact]
    public void Stats_AWaitingNextBlock_KeepsCoresReason()
    {
        var s = DdOracleStatus.Parse(WaitingStats)!;
        Assert.False(s.NextBlockReady);
        Assert.Equal("no valid signed oracle bundle for the candidate block", s.DataError);
        Assert.Null(s.VolatilityPercent);
    }

    [Fact]
    public void Stats_WhileWaiting_ShowsTheLastPriceAndCurrentHealth_NotZeroAndMinusOne()
    {
        // Mainnet 2026-12-09 during a wait: Core reports 0 and -1 for the next block, and a volatility of 0 with no candidate.
        var s = DdOracleStatus.Parse("""
            {"health_percentage":192,"oracle_price_micro_usd":2420,"minting_restricted_reason":"health_state_not_ready",
             "mint_volatility":{"candidate_price_micro_usd":0,"current_volatility":0,"protection_threshold":20,
               "data_error":"v0x03 bundle epoch mismatch (payload=617617, expected=617622)"},
             "next_block_health":{"candidate_height":24704880,"ready":false,"oracle_price_micro_usd":0,"health_percentage":-1,
               "minting_restricted":true,"data_error":"v0x03 bundle epoch mismatch (payload=617617, expected=617622)"}}
            """)!;
        Assert.False(s.NextBlockReady);
        Assert.Equal(2420, s.PriceMicroUsd);
        Assert.False(s.PriceForNextBlock);
        Assert.Equal(192, s.HealthPercent);
        Assert.Null(s.VolatilityPercent);
        Assert.StartsWith("v0x03 bundle epoch mismatch", s.DataError);
    }

    [Theory]
    [InlineData("""{"oracle_price_micro_usd":2417}""")] // no readiness: never guessed
    [InlineData("""{"next_block_health":{"ready":true}}""")] // no price
    [InlineData("not json")]
    [InlineData("[]")]
    public void Stats_WithoutAPriceOrReadiness_IsNotRead(string json) => Assert.Null(DdOracleStatus.Parse(json));

    [Fact]
    public async Task Client_ReadsTheStats_AndA503AsItsCause()
    {
        var ok = new DigiDollarNodeApiClient(new HttpClient(new Handler(HttpStatusCode.OK, ReadyStats)), "http://node");
        Assert.True((await ok.GetOracleStatusAsync(default)).Value!.NextBlockReady);

        var down = new DigiDollarNodeApiClient(new HttpClient(new Handler(HttpStatusCode.ServiceUnavailable, """{"error":"node_not_synced"}""")), "http://node");
        Assert.Equal(MintUnavailableKind.NodeSyncing, (await down.GetOracleStatusAsync(default)).Unavailable!.Kind);
    }

    // ---------- which lock the DGB covers ----------

    /// <summary>The live $100 / 30-day quote: 208,936.70 DGB with the margin, 0.1 DGB fee, at $0.002417 and health 191%.</summary>
    private static MintQuote Quote100(long availableSats)
    {
        const long wallet = 20_893_669_838_643, minimum = 20_686_801_820_439, fee = 10_000_000;
        var src = new CollateralQuote(10_000, 1, 2417, 191, 10_000, 500, minimum, wallet, 24704813);
        var total = wallet + fee;
        return new MintQuote(10_000, 1, wallet, fee, total, 0, DateTimeOffset.UnixEpoch, 2417, 191, 24704813, 24704817,
            availableSats >= total, Math.Max(0, total - availableSats), src, availableSats);
    }

    [Fact]
    public void ThirtyDaysShort_ButNinetyDaysCovered_OffersNinetyDays()
    {
        // The tester's wallet: 206,647.84 DGB, 2,288.96 short at 30 days (500%); 90 days (400%) needs about 167,149.
        var cover = DigiDollarMintViewModel.CoveringTier(Quote100(20_664_784_000_000), 20_664_784_000_000);
        Assert.Equal(2, cover!.Index);
        Assert.Equal(400, cover.RatioPercent);
    }

    [Fact]
    public void OnlyTheLongestLockCovered_OffersIt()
    {
        // 10 years at 200% needs 83,574.68 DGB × 1.02 + 0.1 ≈ 85,246; 7 years at 212% about 90,360.
        var cover = DigiDollarMintViewModel.CoveringTier(Quote100(8_600_000_000_000), 8_600_000_000_000);
        Assert.Equal(9, cover!.Index);
    }

    [Fact]
    public void NoLockCovered_OffersNone() =>
        Assert.Null(DigiDollarMintViewModel.CoveringTier(Quote100(5_000_000_000_000), 5_000_000_000_000));

    [Fact]
    public void TheTilesCountTheLongestLock()
    {
        // At 200% the same DGB covers 2.5 times what it covers at 500%.
        var q = Quote100(20_664_784_000_000);
        var at30Days = DigiDollarMintViewModel.MostAffordableCents(q.AmountCents, q.CollateralSats, q.FeeSats, 20_664_784_000_000)!.Value;
        var at10Years = DigiDollarMintViewModel.MostAffordableCents(q.AmountCents,
            DigiDollarMintViewModel.EstimateCollateralSats(q.CollateralSats, 500, 200), q.FeeSats, 20_664_784_000_000)!.Value;
        Assert.True(at30Days < 10_000);
        Assert.True(at10Years >= 24_000, $"{at10Years}");
    }

    // ---------- going on from the Amount step ----------

    /// <summary>A view model over a wallet holding <paramref name="fraction"/> of what $100 locked for 30 days costs.</summary>
    private static async Task<DigiDollarMintViewModel> WalletWith(decimal fraction) => (await WalletAndEnvWith(fraction)).Vm;

    private static async Task<(DigiDollarMintViewModel Vm, MintTestEnv Env)> WalletAndEnvWith(decimal fraction)
    {
        var probe = new MintTestEnv();
        probe.Fees.Add(1, MintTestEnv.Whale);
        var full = Assert.IsType<QuoteResult.Quoted>(await probe.Service.GetQuoteAsync(10_000, 1)).Quote.TotalSats;

        var env = new MintTestEnv();
        var have = (long)(full * fraction);
        env.Fees.Add(1, have);
        var vm = new DigiDollarMintViewModel(env.Service, env.Api, () => Task.FromResult(have));
        vm.Start(trial: false);
        vm.SetAmount(10_000);
        await vm.QuoteAsync();
        return (vm, env);
    }

    [Fact]
    public async Task ShortForThirtyDays_ButCoveredLonger_CanGoOn_AndStartsOnTheCoveringLock()
    {
        // About 99% of the 30-day cost: short at 500%, covered at 400% (90 days).
        var vm = await WalletWith(0.99m);
        Assert.False(vm.Quote!.FundsCover);
        Assert.True(vm.AmountCanContinue);
        Assert.Equal(DdNextAction.UseLongerLock, vm.Notice!.Action);

        vm.PickCoveringTierIfShort();
        Assert.Equal(2, vm.Tier);
        await vm.QuoteAsync();
        Assert.True(vm.Quote!.FundsCover);
    }

    [Fact]
    public async Task ThePickedLockComesBackShort_AfterAPriceDrop_GoesOnToTheNextCoveringLock()
    {
        var (vm, env) = await WalletAndEnvWith(0.99m); // 30 days short, 90 days (400%) estimated covered
        // DGB falls 22% before the Lock step prices 90 days: 400% now needs about 103% of the old 30-day cost; 350% about 90%.
        env.Api.EstimateFor = (c, t) => DdRead<CollateralEstimate>.Of(MintFixtures.Estimate(c, t, env.Api.Height, priceMicroUsd: MintFixtures.PriceMicroUsd * 78 / 100));

        vm.PickCoveringTierIfShort();
        Assert.Equal(2, vm.Tier);
        await vm.QuoteAsync();

        Assert.Equal(3, vm.Tier);
        Assert.True(vm.Quote!.FundsCover);
    }

    [Fact]
    public async Task ALockThePersonPicked_IsNeverChangedForThem()
    {
        var (vm, env) = await WalletAndEnvWith(0.99m);
        env.Api.EstimateFor = (c, t) => DdRead<CollateralEstimate>.Of(MintFixtures.Estimate(c, t, env.Api.Height, priceMicroUsd: MintFixtures.PriceMicroUsd * 78 / 100));

        vm.SetTier(2); // picked on the Lock step
        await vm.QuoteAsync();

        Assert.Equal(2, vm.Tier);
        Assert.False(vm.Quote!.FundsCover);
        Assert.Equal(DdNextAction.UseLongerLock, vm.Notice!.Action); // offered, not done
    }

    [Fact]
    public async Task ShortForEveryLock_CanPreviewTheLocks_ButNoneIsCovered()
    {
        // 30% of the 30-day cost: even 10 years (200%, 40%) is out of reach.
        var vm = await WalletWith(0.30m);
        Assert.True(vm.AmountCanContinue);
        Assert.Equal(DdNextAction.GetMoreDgb, vm.Notice!.Action);
        vm.PickCoveringTierIfShort();
        Assert.Equal(1, vm.Tier);

        // On the Lock step each lock is priced, says it's short, and stays short (the Lock step's button is off).
        Assert.All(DigiDollarMintViewModel.Tiers.Where(t => t.Index > 0), t => Assert.True(vm.EstimateShort(t)));
        vm.SetTier(9);
        await vm.QuoteAsync();
        Assert.False(vm.Quote!.FundsCover);
        Assert.True(vm.Quote.ShortfallSats > 0);
    }

    [Fact]
    public async Task ShortForEveryLock_IsPreviewOnly()
    {
        // Spec 042 FR-001a: "See lock periods" only when no lock period is covered.
        var none = await WalletWith(0.30m);
        Assert.True(none.AmountCanContinue);
        Assert.True(none.AmountIsPreviewOnly);

        var longer = await WalletWith(0.99m); // 30 days short, 90 days covered
        Assert.True(longer.AmountCanContinue);
        Assert.False(longer.AmountIsPreviewOnly);

        var covered = await WalletWith(1.5m);
        Assert.True(covered.AmountCanContinue);
        Assert.False(covered.AmountIsPreviewOnly);
    }

    [Fact]
    public async Task ThePickedLocksFigures_AreTheQuotes()
    {
        // Spec 042 SC-002: the figures shown for a picked lock are its own quote's, and the tile estimates are close to them.
        var vm = await WalletWith(0.30m);
        foreach (var index in new[] { 1, 5, 9 })
        {
            var tier = DigiDollarConsensus.TierByIndex(index)!;
            var estimate = vm.EstimateCollateralSats(tier)!.Value;
            vm.SetTier(index);
            await vm.QuoteAsync();
            var q = vm.Quote!;
            Assert.False(q.FundsCover);
            Assert.Equal("dd.mint.err.insufficientDgb", vm.Notice!.Key);
            Assert.Equal(vm.Dgb(q.ShortfallSats), vm.Notice.Args[0]);
            Assert.InRange(Math.Abs(estimate - q.CollateralSats), 0, q.CollateralSats / 100);
        }
    }

    [Fact]
    public async Task Short_OffersToChangeTheAmount_OnlyWhileShort()
    {
        // Spec 042: a short wallet can go back and lower the amount from the Lock step's notice.
        Assert.True((await WalletWith(0.30m)).OffersChangeAmount);  // no lock covered: Receive DGB
        Assert.True((await WalletWith(0.99m)).OffersChangeAmount);  // a longer lock is: Use … lock
        Assert.False((await WalletWith(1.5m)).OffersChangeAmount);  // covered: nothing to change

        var env = new MintTestEnv();
        env.Fees.Add(1, 1_000);
        var trial = new DigiDollarMintViewModel(env.Service, env.Api, () => Task.FromResult(1_000L));
        trial.Start(trial: true);
        await trial.QuoteAsync();
        Assert.False(trial.OffersChangeAmount); // the trial's amount is fixed
    }

    [Fact]
    public async Task TheGuidesAmount_StartsAFreshMint_OnThe30DayLock()
    {
        // Spec 042 FR-013: only the amount is carried, also when it matches the amount already there.
        var vm = await WalletWith(1.5m);
        vm.SetTier(9);
        await vm.QuoteAsync();
        var amount = vm.AmountCents;

        vm.TakeGuideAmount(amount);
        Assert.Equal(1, vm.Tier);
        Assert.Equal(amount, vm.AmountCents);
        Assert.Null(vm.Quote);
        Assert.False(vm.Trial);
    }

    [Fact]
    public async Task TheShortfall_IsAlsoGivenInDollars_AtTheQuotesPrice()
    {
        // Spec 042 FR-015: "You need 5.6M DGB more" with what that DGB is worth at the signed price, rounded up to the cent.
        var vm = await WalletWith(0.30m);
        var q = vm.Quote!;
        Assert.Equal((long)Math.Ceiling(q.ShortfallSats * (decimal)q.PriceMicroUsd / 1_000_000_000_000m), vm.ShortfallUsdCents);
        Assert.True(vm.ShortfallUsdCents > 0);

        Assert.Null((await WalletWith(1.5m)).ShortfallUsdCents); // covered: nothing to say
    }

    [Fact]
    public async Task ShortOnLock_OffersTheMostTheDgbCovers_AndThatIsCovered()
    {
        // Spec 042 FR-016: DGB for a $1,000 mint, asking for $5,000: short at every lock, "Mint $9xx instead" at this one.
        var probe = new MintTestEnv();
        probe.Fees.Add(1, MintTestEnv.Whale);
        var have = Assert.IsType<QuoteResult.Quoted>(await probe.Service.GetQuoteAsync(100_000, 1)).Quote.TotalSats;
        var env = new MintTestEnv();
        env.Fees.Add(1, have);
        var vm = new DigiDollarMintViewModel(env.Service, env.Api, () => Task.FromResult(have));
        vm.Start(trial: false);
        vm.SetAmount(500_000);
        await vm.QuoteAsync();
        Assert.False(vm.Quote!.FundsCover);

        var instead = Assert.IsType<long>(vm.MintInsteadCents);
        Assert.InRange(instead, 90_000, 100_000);
        Assert.Equal(0, instead % 100); // whole dollars

        vm.SetAmount(instead);
        await vm.QuoteAsync();
        Assert.Equal(1, vm.Tier);          // same lock
        Assert.True(vm.Quote!.FundsCover); // and now covered
        Assert.Null(vm.MintInsteadCents);
    }

    [Fact]
    public async Task NoMintInstead_WhenEvenTheSmallestIsOutOfReach()
    {
        var vm = await WalletWith(0.30m); // 30% of a $100 mint
        Assert.Null(vm.MintInsteadCents);
        Assert.True(vm.OffersChangeAmount); // "Change amount" still is
    }

    [Fact]
    public async Task ATrialShort_CannotGoOn_AndIsNotPreviewOnly()
    {
        // Spec 042 FR-009: the trial has no Lock step.
        var env = new MintTestEnv();
        env.Fees.Add(1, 1_000);
        var vm = new DigiDollarMintViewModel(env.Service, env.Api, () => Task.FromResult(1_000L));
        vm.Start(trial: true);
        await vm.QuoteAsync();
        Assert.False(vm.Quote!.FundsCover);
        Assert.False(vm.AmountCanContinue);
        Assert.False(vm.AmountIsPreviewOnly);
    }

    [Fact]
    public async Task NoQuote_CannotGoOn()
    {
        var env = new MintTestEnv();
        env.Fees.Add(1, MintTestEnv.Whale);
        var vm = new DigiDollarMintViewModel(env.Service, env.Api, () => Task.FromResult(MintTestEnv.Whale));
        vm.Start(trial: false);
        vm.SetAmount(10_000);
        Assert.False(vm.AmountCanContinue); // not quoted yet

        env.Api.ReadsDown = MintUnavailable.OracleWaiting;
        env.Api.OracleStatus = DdOracleStatus.Parse(WaitingStats);
        Assert.False(await vm.QuoteAsync());
        vm.StopOracleWatch();
        Assert.Null(vm.Quote);
        Assert.False(vm.AmountCanContinue);
        Assert.False(vm.AmountIsPreviewOnly);
    }

    [Fact]
    public async Task ShortForEveryLock_TheLockIsLeftAlone()
    {
        // Spec 042 FR-006: with no lock covered the wallet never moves the lock by itself.
        var vm = await WalletWith(0.30m);
        vm.PickCoveringTierIfShort();
        await vm.QuoteAsync();
        Assert.Equal(1, vm.Tier);
        Assert.False(vm.Quote!.FundsCover);
    }

    [Fact]
    public async Task PickingTheSameLockAgain_QuotesAgain()
    {
        // Spec 042 edge case: the Lock step doesn't re-price by itself; picking a lock (also the same one) asks again.
        var (vm, env) = await WalletAndEnvWith(0.30m);
        vm.SetTier(2);
        await vm.QuoteAsync();
        var before = vm.Quote!.CollateralSats;

        env.Api.EstimateFor = (c, t) => DdRead<CollateralEstimate>.Of(MintFixtures.Estimate(c, t, env.Api.Height, priceMicroUsd: MintFixtures.PriceMicroUsd * 2));
        vm.SetTier(2);
        await vm.QuoteAsync();

        Assert.Equal(2, vm.Tier);
        Assert.True(vm.Quote!.CollateralSats < before);
    }

    [Fact]
    public async Task Covered_GoesOnWithTheLockUnchanged()
    {
        var vm = await WalletWith(1.5m);
        Assert.True(vm.AmountCanContinue);
        vm.PickCoveringTierIfShort();
        Assert.Equal(1, vm.Tier);
    }

    // ---------- the oracle wait ----------

    [Fact]
    public async Task WaitingForTheOracle_QuotesAgainOnceTheNextBlockHasAPrice()
    {
        var env = new MintTestEnv();
        env.Fees.Add(1, MintTestEnv.Whale);
        var vm = new DigiDollarMintViewModel(env.Service, env.Api, () => Task.FromResult(MintTestEnv.Whale));
        vm.Start(trial: false);
        vm.SetAmount(10_000);

        env.Api.ReadsDown = MintUnavailable.OracleWaiting;
        env.Api.OracleStatus = DdOracleStatus.Parse(WaitingStats);
        Assert.False(await vm.QuoteAsync());
        Assert.Equal("dd.mint.err.oracleWaiting", vm.Notice!.Key);
        Assert.True(vm.WatchingOracle);

        // Still waiting: reads the feed, no new quote.
        Assert.False(await vm.OracleTickAsync());
        Assert.False(vm.Oracle!.NextBlockReady);

        // Signed: quotes again by itself, and stops watching.
        env.Api.ReadsDown = null;
        env.Api.OracleStatus = DdOracleStatus.Parse(ReadyStats);
        Assert.True(await vm.OracleTickAsync());
        Assert.NotNull(vm.Quote);
        Assert.Null(vm.Notice);
        Assert.False(vm.WatchingOracle);
        vm.Dispose();
    }

    private sealed class Handler(HttpStatusCode status, string body) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body) });
    }

    [Fact]
    public async Task TheFeed_ReadsOnceWhileFresh_AndAgainOnceStale()
    {
        var api = new FakeDdNodeApi { OracleStatus = DdOracleStatus.Parse(ReadyStats) };
        var now = DateTimeOffset.Parse("2026-12-09T10:00:00Z");
        var feed = new DdOracleFeed(api, () => now);

        await feed.RefreshIfStaleAsync(TimeSpan.FromSeconds(30)); // the Mint card
        await feed.RefreshIfStaleAsync(TimeSpan.FromSeconds(30)); // the pricing panel's card, same visit
        Assert.Equal(1, api.OracleReads);
        Assert.True(feed.Status!.NextBlockReady);

        now = now.AddSeconds(31);
        await feed.RefreshIfStaleAsync(TimeSpan.FromSeconds(30));
        Assert.Equal(2, api.OracleReads);
    }

    [Fact]
    public async Task TheFeed_WithNoNodeForTheNetwork_ForgetsTheLastNetworksPrice()
    {
        var api = new FakeDdNodeApi { OracleStatus = DdOracleStatus.Parse(WaitingStats) };
        var feed = new DdOracleFeed(api);
        await feed.RefreshAsync();
        Assert.True(feed.Waiting);

        api.OracleStatus = null; // switched to a network with no node API
        await feed.RefreshAsync();
        Assert.Null(feed.Status);
        Assert.False(feed.Waiting);
    }

    [Fact]
    public async Task TheHubShowsTheNodesSignedPrice_InPlaceOfDigibyteIos()
    {
        var api = new FakeDdNodeApi { OracleStatus = DdOracleStatus.Parse(ReadyStats) };
        var feed = new DdOracleFeed(api);
        var fromSite = new NetworkHealth { Available = true, NodeHeight = 24_705_211, OraclePriceMicroUsd = 2_500, OracleHeight = 24_705_100, ErrActive = true };

        Assert.Same(fromSite, feed.Prefer(fromSite)); // nothing read yet: digibyte.io's stays
        await feed.RefreshAsync();
        var shown = feed.Prefer(fromSite)!;

        Assert.True(shown.OracleFromNode);
        Assert.Equal(feed.Status!.PriceMicroUsd, shown.OraclePriceMicroUsd);
        Assert.False(shown.OracleReportedStale);
        Assert.True(shown.ErrActive); // the node's stats don't carry protection flags: digibyte.io's stay
        Assert.Null(feed.Prefer(null));
        var down = new NetworkHealth { Available = false };
        Assert.Same(down, feed.Prefer(down));
    }

    [Fact]
    public async Task WhileTheNextBlockWaits_TheHubsPriceIsTheLastSignedOne_MarkedStale()
    {
        var feed = new DdOracleFeed(new FakeDdNodeApi { OracleStatus = DdOracleStatus.Parse(WaitingStats) });
        await feed.RefreshAsync();
        var shown = feed.Prefer(new NetworkHealth { Available = true, NodeHeight = 100 })!;
        Assert.True(shown.OracleReportedStale);
        Assert.True(shown.OraclePriceMicroUsd > 0);
    }

    [Theory]
    // $100 × 200% ÷ $0.002414 = 82,850.04 DGB; +1% = 83,678.54; + 0.1 DGB fee
    [InlineData(2_414, 191, 8_367_854_183_928L + 10_000_000L)]
    // under 150% health Core adds 25%: 250% → 103,562.55 DGB; +1% = 104,598.18; + fee
    [InlineData(2_414, 140, 10_459_817_729_909L + 10_000_000L)]
    [InlineData(0, 191, 0L)]
    public void TheSmallestVault_CostsTheLongestLockOnA100DollarMint(long price, int health, long expected)
    {
        Assert.Equal(expected, DigiDollarMintViewModel.SmallestVaultSats(price, health));
    }
}
