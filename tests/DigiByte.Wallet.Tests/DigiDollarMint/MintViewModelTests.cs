using DigiByte.Wallet.Models;
using DigiByte.Web.Services;
using Xunit;

namespace DigiByte.Wallet.Tests.DigiDollarMint;

/// <summary>Spec 016 US8: the mint screens' state over the real service and the fake node.</summary>
public class MintViewModelTests
{
    private readonly MintTestEnv _env = new();
    private DateTimeOffset _now = MintTestEnv.Start;

    private DigiDollarMintViewModel Vm()
    {
        var vm = new DigiDollarMintViewModel(_env.Service, _env.Api, () => Task.FromResult(MintTestEnv.Whale), () => _now);
        vm.Start(trial: false);
        return vm;
    }

    [Fact]
    public async Task AQuoteIsFreshFor60SecondsThenExpires()
    {
        _env.Fees.Add(1, MintTestEnv.Whale);
        var vm = Vm();
        vm.SetAmount(100_000);
        Assert.True(await vm.QuoteAsync());
        Assert.False(vm.QuoteExpired);
        Assert.Equal(TimeSpan.FromSeconds(60), vm.QuoteLeft);

        _now = _now.AddSeconds(59);
        Assert.False(vm.QuoteExpired);
        _now = _now.AddSeconds(1);
        Assert.True(vm.QuoteExpired);
        Assert.Equal(TimeSpan.Zero, vm.QuoteLeft);
    }

    [Fact]
    public async Task SwitchingWallets_ForgetsTheLastWalletsDgbAndQuote()
    {
        _env.Fees.Add(1, MintTestEnv.Whale);
        var wallet = "a|mainnet";
        var vm = new DigiDollarMintViewModel(_env.Service, _env.Api, () => Task.FromResult(MintTestEnv.Whale), () => _now, () => wallet);
        Assert.False(vm.FollowWallet()); // first visit: nothing to forget
        vm.Start(trial: false);
        vm.SetAmount(10_000);
        Assert.True(await vm.QuoteAsync());
        Assert.NotNull(vm.AvailableSats);

        Assert.False(vm.FollowWallet()); // same wallet: the amount and quote stay

        wallet = "b|mainnet";
        Assert.True(vm.FollowWallet());
        Assert.Null(vm.AvailableSats);
        Assert.Null(vm.Quote);
        Assert.Equal(0, vm.AmountCents);
        Assert.False(vm.AvailableFromQuote);
    }

    [Fact]
    public async Task AQuoteStillRunningForTheOldWallet_IsDropped()
    {
        _env.Fees.Add(1, MintTestEnv.Whale);
        var wallet = "a|mainnet";
        var vm = new DigiDollarMintViewModel(_env.Service, _env.Api, () => Task.FromResult(MintTestEnv.Whale), () => _now, () => wallet);
        vm.FollowWallet();
        vm.Start(trial: false);
        vm.SetAmount(10_000);

        // Switch while the quote is counting the old wallet's DGB (the fake answers at once, so switch from inside it).
        vm.Changed += () =>
        {
            if (vm.Phase == Wallet.Services.DigiDollarMint.QuotePhase.CountingDgb && wallet == "a|mainnet")
            {
                wallet = "b|mainnet";
                vm.FollowWallet();
            }
        };
        Assert.False(await vm.QuoteAsync());
        Assert.Equal("b|mainnet", wallet);

        Assert.Null(vm.Quote);
        Assert.Null(vm.AvailableSats);
        Assert.False(vm.Quoting);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AQuoteStillRunningForTheOldAmount_IsDropped(bool startAgain)
    {
        // Spec 042 review: the guide hands over a new amount (a fresh mint) while the last quote is still on its way.
        _env.Fees.Add(1, MintTestEnv.Whale);
        var vm = Vm();
        vm.SetAmount(10_000);
        var changed = false;
        vm.Changed += () =>
        {
            if (!changed && vm.Phase == Wallet.Services.DigiDollarMint.QuotePhase.CountingDgb)
            {
                changed = true;
                if (startAgain) vm.Start(trial: false);
                vm.SetAmount(250_000);
            }
        };
        Assert.False(await vm.QuoteAsync());
        Assert.True(changed);

        Assert.Equal(250_000, vm.AmountCents);
        Assert.Null(vm.Quote);    // not the $100 answer
        Assert.False(vm.Quoting); // so the screen asks for the new amount
        Assert.True(await vm.QuoteAsync());
        Assert.Equal(250_000, vm.Quote!.AmountCents);
    }

    [Fact]
    public async Task AQuoteWalksItsStepsInOrder_AndClearsThemWhenDone()
    {
        _env.Fees.Add(1, MintTestEnv.Whale);
        var vm = Vm();
        vm.SetAmount(100_000);
        var seen = new List<Wallet.Services.DigiDollarMint.QuotePhase>();
        vm.Changed += () => { if (vm.Phase is { } p && (seen.Count == 0 || seen[^1] != p)) seen.Add(p); };

        Assert.True(await vm.QuoteAsync());

        Assert.Equal([Wallet.Services.DigiDollarMint.QuotePhase.AskingNode, Wallet.Services.DigiDollarMint.QuotePhase.CheckingQuote,
            Wallet.Services.DigiDollarMint.QuotePhase.CountingDgb], seen);
        Assert.Null(vm.Phase);
        Assert.Null(vm.QuoteStartedAt);
    }

    [Fact]
    public async Task AQuoteExpiresWhenTheTipPassesItsUsableUntilHeight()
    {
        _env.Fees.Add(1, MintTestEnv.Whale);
        var vm = Vm();
        vm.SetAmount(100_000);
        await vm.QuoteAsync();

        _env.Api.Health = _env.Api.Health with { NodeHeight = vm.Quote!.UsableUntilHeight };
        await vm.CheckTipAsync();
        Assert.False(vm.QuoteExpired);

        _env.Api.Health = _env.Api.Health with { NodeHeight = vm.Quote.UsableUntilHeight + 1 };
        await vm.CheckTipAsync();
        Assert.True(vm.QuoteExpired);
    }

    [Fact]
    public async Task ConfirmingAnExpiredQuoteSendsNothingAndOffersAFreshPrice()
    {
        _env.Fees.Add(1, MintTestEnv.Whale);
        var vm = Vm();
        vm.SetAmount(100_000);
        await vm.QuoteAsync();
        _now = _now.AddMinutes(2);

        Assert.False(await vm.ConfirmAsync());
        Assert.Equal(DdNextAction.FreshPrice, vm.Notice!.Action);
        Assert.Empty(_env.Api.Broadcasts);
    }

    /// <summary>Spec 042 SC-003: a quote the DGB doesn't cover is never sent, even if Confirm is reached.</summary>
    [Fact]
    public async Task ConfirmWhileShort_SendsNothing()
    {
        _env.Fees.Add(1, 100_000_000); // 1 DGB
        var vm = new DigiDollarMintViewModel(_env.Service, _env.Api, () => Task.FromResult(100_000_000L), () => _now);
        vm.Start(trial: false);
        vm.SetAmount(10_000);
        await vm.QuoteAsync();
        Assert.False(vm.Quote!.FundsCover);
        Assert.True(vm.AmountCanContinue);

        Assert.False(await vm.ConfirmAsync());
        Assert.Null(vm.Minted);
        Assert.Empty(_env.Api.Broadcasts);
    }

    /// <summary>Spec 042 edge case: DGB held by a mint waiting for a block says wait, and the lock periods can still be previewed.</summary>
    [Fact]
    public async Task HeldDgbShort_CanStillPreview()
    {
        _env.Fees.Add(1, MintTestEnv.Whale);
        var vm = Vm();
        vm.SetAmount(10_000);
        await vm.QuoteAsync();
        Assert.True(await vm.ConfirmAsync());

        vm.Start(trial: false);
        vm.SetAmount(10_000);
        await vm.QuoteAsync();

        Assert.Equal("dd.mint.err.heldDgb", vm.Notice!.Key);
        Assert.True(vm.AmountCanContinue);
        Assert.Equal(vm.CoveringTier() is null, vm.AmountIsPreviewOnly);
    }

    [Fact]
    public async Task AConfirmedMintIsKept()
    {
        _env.Fees.Add(1, MintTestEnv.Whale);
        var vm = Vm();
        vm.SetAmount(10_000);
        await vm.QuoteAsync();

        var sent = await vm.ConfirmAsync();
        Assert.Null(vm.Notice);
        Assert.True(sent);
        Assert.Equal(10_000, vm.Minted!.AmountCents);
        Assert.Null(vm.Notice);
        Assert.Equal(_now, vm.MintedAt); // the sealing clock's start, kept when the page is left and reopened

        vm.Start(trial: false);
        Assert.Null(vm.Minted);
        Assert.Null(vm.MintedAt);
    }

    /// <summary>A reload mid-seal empties the view model: the saved attempt brings the mint and its sealing clock back.</summary>
    [Fact]
    public async Task AMintSentBeforeAReloadIsPickedUpAgain()
    {
        _env.Fees.Add(1, MintTestEnv.Whale);
        var vm = Vm();
        vm.SetAmount(25_000);
        await vm.QuoteAsync();
        Assert.True(await vm.ConfirmAsync());

        var saved = await _env.Service.GetLatestMintAttemptAsync();
        Assert.Equal(vm.Minted!.Txid, saved!.Txid);

        _now = _now.AddMinutes(3);
        var reloaded = Vm();
        reloaded.Resume(saved);
        Assert.Equal(saved, reloaded.Minted);
        Assert.Equal(saved.CreatedAt, reloaded.MintedAt);
        Assert.Equal(25_000, reloaded.AmountCents);
        Assert.Equal(saved.Tier, reloaded.Tier);
        Assert.False(reloaded.Trial);
        Assert.Equal(saved.CreatedAt.AddSeconds((saved.UnlockHeight - saved.BuildHeight) * 15.0), reloaded.MintedUnlockEstimate);
    }

    /// <summary>"DGB available" is what a mint can use: after a mint, its coin is held until it's in a block, and the notice says wait.</summary>
    [Fact]
    public async Task DgbHeldByAMintWaitingForABlockIsNotAvailable()
    {
        _env.Fees.Add(1, MintTestEnv.Whale);
        var vm = Vm();
        vm.SetAmount(10_000);
        await vm.QuoteAsync();
        Assert.Equal(MintTestEnv.Whale, vm.AvailableSats);
        Assert.Equal(0, vm.HeldSats);
        Assert.True(await vm.ConfirmAsync());

        vm.Start(trial: false); // "Mint another"
        vm.SetAmount(10_000);
        await vm.QuoteAsync();

        Assert.Equal(0, vm.AvailableSats);
        Assert.Equal(MintTestEnv.Whale, vm.HeldSats);
        Assert.Equal("dd.mint.err.heldDgb", vm.Notice!.Key);
        Assert.Equal(DdNextAction.WaitForNode, vm.Notice.Action);
    }

    [Fact]
    public async Task AQuoteNotCoveredSaysHowMuchMoreDgbIsNeeded()
    {
        _env.Fees.Add(1, 100_000_000);
        var vm = Vm();
        vm.SetAmount(100_000);
        Assert.True(await vm.QuoteAsync());

        Assert.False(vm.Quote!.FundsCover);
        Assert.Equal("dd.mint.err.insufficientDgb", vm.Notice!.Key);
        Assert.Equal(DdNextAction.GetMoreDgb, vm.Notice.Action);
    }

    [Fact]
    public async Task ANodeThatCannotAnswerIsNamed()
    {
        _env.Api.ReadsDown = MintUnavailable.NodeSyncing;
        var vm = Vm();
        vm.SetAmount(100_000);

        Assert.False(await vm.QuoteAsync());
        Assert.Equal("dd.mint.err.syncing", vm.Notice!.Key);
        Assert.Equal(DdNextAction.WaitForNode, vm.Notice.Action);
    }

    [Fact]
    public void TheTrialIsTierZeroAndCannotBeChanged()
    {
        var vm = Vm();
        vm.Start(trial: true);
        vm.SetTier(5);

        Assert.Equal(0, vm.Tier);
        Assert.Equal(DigiDollarMintViewModel.MinCents, vm.AmountCents);
    }

    [Fact]
    public void AnAmountOutsideTheRangeIsNotQuoted()
    {
        var vm = Vm();
        vm.SetAmount(9_999);
        Assert.False(vm.AmountInRange);
        vm.SetAmount(10_000_001);
        Assert.False(vm.AmountInRange);
        vm.SetAmount(10_000);
        Assert.True(vm.AmountInRange);
    }

    [Theory]
    [InlineData(0, 1, "hour")]
    [InlineData(1, 30, "day")]
    [InlineData(3, 180, "day")]
    [InlineData(4, 1, "year")]
    [InlineData(9, 10, "year")]
    public void TierLengthsReadAsPeopleSayThem(int tier, int count, string unit) =>
        Assert.Equal((count, unit), DigiDollarMintViewModel.Length(DigiByte.Crypto.DigiDollar.DigiDollarConsensus.TierByIndex(tier)!));

    [Fact]
    public void AStaleList_SaysWhy_NotAlwaysThatTheNodeIsUnreachable()
    {
        var keys = Enum.GetValues<MintUnavailableKind>().Select(k => DdMintNotices.StaleCause(new MintUnavailable(k)).Key).ToList();
        Assert.All(keys, k => Assert.StartsWith("dd.stale.", k));
        Assert.Equal(keys.Count, keys.Distinct().Count());
        Assert.Equal("dd.stale.syncing", DdMintNotices.StaleCause(new MintUnavailable(MintUnavailableKind.NodeSyncing)).Key);
        Assert.Equal([12], DdMintNotices.StaleCause(new MintUnavailable(MintUnavailableKind.IndexBehind, 12)).Args);
        Assert.Equal("dd.stale.indexBehindNoLag", DdMintNotices.StaleCause(new MintUnavailable(MintUnavailableKind.IndexBehind)).Key);
        Assert.Equal("dd.stale.unreachable", DdMintNotices.StaleCause(null).Key);
    }

    [Fact]
    public void WaitingForTheOracle_IsNotCalledUnreachable()
    {
        Assert.Equal("dd.mint.err.oracleWaiting", DdMintNotices.For(MintUnavailable.OracleWaiting).Key);
        Assert.Equal("dd.redeem.err.oracleWaiting", DdMintNotices.ForRedeem(MintUnavailable.OracleWaiting).Key);
        Assert.Equal(DdNextAction.WaitForNode, DdMintNotices.For(MintUnavailable.OracleWaiting).Action);
    }

    [Fact]
    public void EveryUnavailabilityAndMintResultHasAMessage()
    {
        foreach (MintUnavailableKind kind in Enum.GetValues<MintUnavailableKind>())
            Assert.StartsWith("dd.mint.err.", DdMintNotices.For(new MintUnavailable(kind)).Key);

        // The redeem screen never says that minting waits.
        foreach (MintUnavailableKind kind in Enum.GetValues<MintUnavailableKind>())
        {
            var key = DdMintNotices.ForRedeem(new MintUnavailable(kind)).Key;
            Assert.True(key.StartsWith("dd.redeem.err.") || key == "dd.mint.err.disabled", key);
        }
        Assert.Equal([7], DdMintNotices.ForRedeem(new MintUnavailable(MintUnavailableKind.IndexBehind, 7)).Args);

        static string F(long v) => v.ToString();
        Assert.Equal(DdNextAction.Consolidate, DdMintNotices.For(new MintResult.MergeNeeded(60, 1), F, F)!.Action);
        Assert.Equal(DdNextAction.FreshPrice, DdMintNotices.For(new MintResult.Rejected("bad-mint"), F, F)!.Action);
        Assert.Equal("dd.mint.err.ownerKeyGap",
            DdMintNotices.For(new MintResult.Refused(new MintRefusal(MintRefusalReason.OwnerKeyGap)), F, F)!.Key);
    }

    /// <summary>"Mint the most you can": collateral scales with the amount, the fee doesn't; 2% under, whole dollars, capped.</summary>
    [Theory]
    // $1,000 takes 100,000 DGB of collateral; 50,000.1 DGB available with a 0.1 DGB fee covers $500, less 2% = $490.
    [InlineData(100_000L, 10_000_000_000_000L, 10_000_000L, 5_000_010_000_000L, 49_000L)]
    // Rounded down to whole dollars: $490.98 becomes $490.
    [InlineData(100_000L, 10_000_000_000_000L, 0L, 5_010_000_000_000L, 49_000L)]
    // Plenty of DGB: capped at the $100,000 maximum.
    [InlineData(10_000L, 100_000_000L, 10_000_000L, 1_000_000_000_000_000L, DigiDollarMintViewModel.MaxCents)]
    // Not even the fee: nothing.
    [InlineData(10_000L, 1_000_000_000_000L, 10_000_000L, 5_000_000L, 0L)]
    public void MostAffordable(long quoted, long collateral, long fee, long available, long expected) =>
        Assert.Equal(expected, DigiDollarMintViewModel.MostAffordableCents(quoted, collateral, fee, available));

    [Fact]
    public void MostAffordable_NeedsACollateralFigure() =>
        Assert.Null(DigiDollarMintViewModel.MostAffordableCents(10_000, 0, 10_000_000, 1_000_000_000));

    /// <summary>The lock-period tiles: once a tier is quoted, every tier has an estimate, kept while the tier changes and dropped with the amount.</summary>
    [Fact]
    public async Task TheTilesEstimateEveryTierFromTheLastQuoteForThisAmount()
    {
        _env.Fees.Add(1, MintTestEnv.Whale);
        var vm = Vm();
        vm.SetAmount(100_000);
        var thirty = DigiDollarMintViewModel.Tiers.First(t => t.Index == 1);
        var tenYears = DigiDollarMintViewModel.Tiers.First(t => t.Index == 9);
        Assert.Null(vm.EstimateCollateralSats(tenYears));

        await vm.QuoteAsync();
        var quoted = vm.Quote!.CollateralSats;
        Assert.Equal(quoted, vm.EstimateCollateralSats(thirty));
        Assert.Equal(DigiDollarMintViewModel.EstimateCollateralSats(quoted, thirty.RatioPercent, tenYears.RatioPercent), vm.EstimateCollateralSats(tenYears));
        Assert.True(vm.EstimateCollateralSats(tenYears) < quoted);

        vm.SetTier(9); // the quote is dropped until the next one; the estimate stays
        Assert.Null(vm.Quote);
        Assert.NotNull(vm.EstimateCollateralSats(thirty));

        vm.SetAmount(50_000);
        Assert.Null(vm.EstimateCollateralSats(thirty));
    }

    [Theory]
    [InlineData(500, 200, 100_000_000_000L, 40_000_000_000L)]
    [InlineData(500, 500, 123L, 123L)]
    [InlineData(0, 200, 100L, 0L)]
    public void EstimatesScaleWithTheRatio(int quotedRatio, int ratio, long quotedSats, long expected) =>
        Assert.Equal(expected, DigiDollarMintViewModel.EstimateCollateralSats(quotedSats, quotedRatio, ratio));

    [Theory]
    [InlineData(7_214_285_714_286L, "72,143")]
    [InlineData(49_999_999L, "0")]
    [InlineData(99_999_949_999_999L, "999,999")]
    [InlineData(99_999_999_999_999L, "1M")] // rounds to a million: said as one
    [InlineData(721_428_571_428_571L, "7.2M")]
    [InlineData(100_000_000_000_000L, "1M")]
    public void TilesShowWholeCoinsOrMillions(long sats, string expected) =>
        Assert.Equal(expected, DigiDollarMintViewModel.CompactDgb(sats, System.Globalization.CultureInfo.GetCultureInfo("en-US")));

    [Theory]
    [InlineData(565_889_736_000_000L, "5,658,897 DGB")] // from a million, whole coins: fits a phone's figures row (spec 042)
    [InlineData(99_999_999_000_000L, "999,999.99 DGB")]
    [InlineData(1_234_567_890L, "12.35 DGB")]
    public void TheFiguresRow_DropsHundredthsFromAMillionUp(long sats, string expected) =>
        Assert.Equal(expected, DigiDollarMintViewModel.FigureDgb(sats, System.Globalization.CultureInfo.GetCultureInfo("en-US")));

    /// <summary>Before an amount is picked, the smallest mint is quoted so the tiles can say what the DGB covers; it is never the quote.</summary>
    [Fact]
    public async Task TheProbeGivesTheAvailableDgbAndTheMostAffordable_WithoutAQuote()
    {
        _env.Fees.Add(1, MintTestEnv.Whale);
        var vm = Vm();
        Assert.Null(vm.MostAffordableCents());

        await vm.ProbeAsync();

        Assert.Null(vm.Quote);
        Assert.True(vm.AvailableFromQuote);
        Assert.Equal(MintTestEnv.Whale, vm.AvailableSats);
        Assert.True(vm.MostAffordableCents() >= DigiDollarMintViewModel.MinCents);
        Assert.False(vm.Probing);

        vm.Start(trial: false); // a new mint asks again
        Assert.Null(vm.MostAffordableCents());
    }

    [Fact]
    public async Task ATrialDoesNotProbe()
    {
        _env.Fees.Add(1, MintTestEnv.Whale);
        var vm = Vm();
        vm.Start(trial: true);

        await vm.ProbeAsync();

        Assert.False(vm.AvailableFromQuote);
    }
}
