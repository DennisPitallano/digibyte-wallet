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
}
