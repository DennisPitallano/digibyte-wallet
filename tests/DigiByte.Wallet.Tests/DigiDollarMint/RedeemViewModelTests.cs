using DigiByte.Wallet.Models;
using DigiByte.Web.Services;
using Xunit;

namespace DigiByte.Wallet.Tests.DigiDollarMint;

/// <summary>Spec 016 US10: the redeem screen's figures and what changed between review and confirm.</summary>
public class RedeemViewModelTests
{
    private static PreparedRedeem Prep(long burn = 10_000, long required = 10_000, long fee = 10_000_000, long collateral = 7_000_000_000_000, long change = 0) => new()
    {
        Vault = new VaultKey(new string('a', 64), 0),
        BurnCents = burn,
        RequiredBurnCents = required,
        Emergency = required > 10_000,
        ErrRatioBps = 12_500,
        Health = 80,
        FeeSats = fee,
        CollateralReturnSats = collateral,
        DdChangeCents = change,
        DdInputs = [],
        FeeInputs = [],
        ComputedAtHeight = 1000,
    };

    [Fact]
    public void OnlyTheFiguresThatMovedAreFlagged()
    {
        Assert.Equal(RedeemChange.None, DigiDollarRedeemViewModel.Diff(Prep(), Prep()));
        Assert.Equal(RedeemChange.Burn | RedeemChange.DdChange,
            DigiDollarRedeemViewModel.Diff(Prep(), Prep(burn: 12_500, required: 12_500, change: 500)));
        Assert.Equal(RedeemChange.Fee, DigiDollarRedeemViewModel.Diff(Prep(), Prep(fee: 12_000_000)));
    }

    [Fact]
    public void TheEmergencyExtraIsInDollarsAndAsAPercentageOfThePrincipal()
    {
        var (extra, percent) = DigiDollarRedeemViewModel.EmergencyExtra(Prep(burn: 12_500, required: 12_500), 10_000);
        Assert.Equal(2_500, extra);
        Assert.Equal(25.0m, percent);
    }

    [Fact]
    public void ChangeTooSmallToKeep_IsSaidOnTheReview_AndOnlyThen()
    {
        // $100 to return, $100.50 burned: the 50 ¢ left over is under the $1 minimum, so it goes with the burn.
        Assert.Equal(50, DigiDollarRedeemViewModel.SmallChangeBurned(Prep(burn: 10_050, required: 10_000)));
        Assert.Null(DigiDollarRedeemViewModel.SmallChangeBurned(Prep(burn: 10_000, required: 10_000)));
        // An emergency redeem's extra is in the requirement, not left-over change: no note for it.
        Assert.Null(DigiDollarRedeemViewModel.SmallChangeBurned(Prep(burn: 12_500, required: 12_500)));
    }

    [Fact]
    public void AtFullHealthThereIsNoExtra() =>
        Assert.Equal((0L, 0m), DigiDollarRedeemViewModel.EmergencyExtra(Prep(), 10_000));

    [Fact]
    public async Task WhileTheNodeIsUnreachable_ARecheckShowsTheReviewOnceItAnswers()
    {
        var rc = await RedeemFixture.UnlockableAsync();
        var vm = new DigiDollarRedeemViewModel(rc.Env.Service);
        rc.Env.Fees.ReadFails = true;

        await vm.PrepareAsync(rc.Key);
        Assert.True(vm.WaitingForNode);

        await vm.RecheckAsync(); // still down: the notice stays
        Assert.True(vm.WaitingForNode);
        Assert.Equal("dd.redeem.err.unreachable", vm.Notice!.Key);

        rc.Env.Fees.ReadFails = false;
        await vm.RecheckAsync();

        Assert.NotNull(vm.Prepared);
        Assert.Null(vm.Notice);
        Assert.False(vm.WaitingForNode);
    }

    [Fact]
    public async Task ARefusal_IsNotRecheckedOnItsOwn()
    {
        var rc = await RedeemFixture.UnlockableAsync(ddCents: [100]); // too little DigiDollar: nothing to wait for
        var vm = new DigiDollarRedeemViewModel(rc.Env.Service);
        await vm.PrepareAsync(rc.Key);

        Assert.NotNull(vm.ShortfallCents);
        Assert.Equal(MintRefusalReason.InsufficientDd, vm.Shortfall!.Reason);
        Assert.NotNull(vm.Shortfall.RequiredCents);
        Assert.False(vm.WaitingForNode);
    }

    [Fact]
    public async Task AVaultStillLockedSaysSo()
    {
        var env = new MintTestEnv();
        var vm = new DigiDollarRedeemViewModel(env.Service);
        await vm.PrepareAsync(new VaultKey(new string('b', 64), 0));

        Assert.Null(vm.Prepared);
        Assert.NotNull(vm.Notice);
    }
}
