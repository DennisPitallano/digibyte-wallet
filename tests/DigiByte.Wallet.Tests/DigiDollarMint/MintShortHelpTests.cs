using DigiByte.Crypto.DigiDollar;
using DigiByte.Wallet.Models;
using DigiByte.Web.Services;
using Xunit;

namespace DigiByte.Wallet.Tests.DigiDollarMint;

/// <summary>Spec 043: help for minting without enough DGB — tile shares, Receive filled in, Back to mint, the 10-year line.</summary>
public class MintShortHelpTests
{
    private const long Dgb = 100_000_000;

    /// <summary>A view model over a wallet holding <paramref name="fraction"/> of what $100 locked for 30 days costs, quoted at 30 days.</summary>
    private static async Task<DigiDollarMintViewModel> WalletWith(decimal fraction, bool trial = false)
    {
        var probe = new MintTestEnv();
        probe.Fees.Add(1, MintTestEnv.Whale);
        var full = Assert.IsType<QuoteResult.Quoted>(await probe.Service.GetQuoteAsync(10_000, 1)).Quote.TotalSats;

        var env = new MintTestEnv();
        var have = (long)(full * fraction);
        env.Fees.Add(1, have);
        var vm = new DigiDollarMintViewModel(env.Service, env.Api, () => Task.FromResult(have));
        vm.Start(trial);
        if (!trial) vm.SetAmount(10_000);
        await vm.QuoteAsync();
        return vm;
    }

    private static LockTier TierAt(int index) => DigiDollarConsensus.TierByIndex(index)!;

    // ---------- US1: the share on each tile ----------

    [Fact]
    public void Share_NothingAvailable_IsZero() =>
        Assert.Equal(new DdCoverShare(DdCoverShareKind.Zero), DigiDollarMintViewModel.CoverShare(0, 1_000 * Dgb));

    [Fact]
    public void Share_BelowOnePercent_IsUnderOne() =>
        Assert.Equal(new DdCoverShare(DdCoverShareKind.UnderOne), DigiDollarMintViewModel.CoverShare(9 * Dgb, 1_000 * Dgb));

    [Theory]
    [InlineData(409, 1_000, 40)] // 40.9% rounds down
    [InlineData(10, 1_000, 1)]
    [InlineData(995, 1_000, 99)]
    [InlineData(1_000, 1_000, 99)] // not covered by the tile's test: never 100%
    [InlineData(2_000, 1_000, 99)]
    public void Share_IsRoundedDown_AndKeptUnder100(long have, long need, int expected) =>
        Assert.Equal(new DdCoverShare(DdCoverShareKind.Percent, expected), DigiDollarMintViewModel.CoverShare(have * Dgb, need * Dgb));

    [Fact]
    public void Share_WithoutANeed_IsNull() => Assert.Null(DigiDollarMintViewModel.CoverShare(5 * Dgb, 0));

    [Fact]
    public async Task Tiles_TheDgbDoesNotCover_HaveAShare_ThatFallsAsTheRatioRises()
    {
        var vm = await WalletWith(0.30m); // 30% of the 30-day cost: no lock covered
        var shares = Enumerable.Range(1, 9).Select(i => vm.CoverShare(TierAt(i))).ToList();
        Assert.All(shares, s => Assert.Equal(DdCoverShareKind.Percent, s!.Value.Kind));
        for (var i = 1; i < shares.Count; i++) Assert.True(shares[i]!.Value.Percent >= shares[i - 1]!.Value.Percent);
        Assert.InRange(shares[0]!.Value.Percent, 25, 30); // 30 days: about 30%, a little under for the fee
    }

    [Fact]
    public async Task ThePickedTile_UsesItsOwnQuote()
    {
        var vm = await WalletWith(0.30m);
        var q = vm.Quote!;
        var expected = DigiDollarMintViewModel.CoverShare(vm.AvailableSats!.Value, q.CollateralSats + q.FeeSats);
        Assert.Equal(expected, vm.CoverShare(TierAt(q.Tier)));
    }

    [Fact]
    public async Task ACoveredTile_HasNoShare()
    {
        var vm = await WalletWith(1.5m);
        Assert.All(Enumerable.Range(1, 9), i => Assert.Null(vm.CoverShare(TierAt(i))));
    }

    [Fact]
    public async Task OnlyTheLongerLocks_Covered_KeepTheirMark_TheOthersHaveAShare()
    {
        var vm = await WalletWith(0.99m); // short at 30 days, covered from 90 days on
        Assert.NotNull(vm.CoverShare(TierAt(1)));
        Assert.Null(vm.CoverShare(TierAt(9)));
    }

    [Fact]
    public async Task TheTrial_HasNoShares()
    {
        var vm = await WalletWith(0.01m, trial: true);
        Assert.Null(vm.CoverShare(TierAt(1)));
    }

    [Fact]
    public void BeforeAnyQuote_ThereIsNoShare()
    {
        var env = new MintTestEnv();
        var vm = new DigiDollarMintViewModel(env.Service, env.Api, () => Task.FromResult(5L));
        vm.Start(trial: false);
        vm.SetAmount(10_000);
        Assert.Null(vm.CoverShare(TierAt(1)));
    }

    // ---------- US2: Receive filled in, and back ----------

    [Fact]
    public async Task TheReceiveAmount_IsTheShortfallPlusTwoPercent_InWholeDgbUp()
    {
        var vm = await WalletWith(0.30m);
        var q = vm.Quote!;
        var sats = Assert.IsType<long>(vm.ReceiveShortfallSats);
        Assert.Equal(0, sats % Dgb);
        Assert.Equal((long)Math.Ceiling(q.ShortfallSats * 1.02m / Dgb) * Dgb, sats);
        Assert.True(sats >= q.ShortfallSats);
    }

    [Fact]
    public async Task TheReceiveAmount_IsThePickedLocks_EvenWhenNoLockIsCovered()
    {
        var vm = await WalletWith(0.30m);
        Assert.Equal(1, vm.Quote!.Tier);
        Assert.Equal((long)Math.Ceiling(vm.Quote.ShortfallSats * 1.02m / Dgb) * Dgb, vm.ReceiveShortfallSats);
    }

    [Fact]
    public async Task NoReceiveAmount_WhenCovered_OrBeforeAQuote()
    {
        Assert.Null((await WalletWith(1.5m)).ReceiveShortfallSats);
        var env = new MintTestEnv();
        var vm = new DigiDollarMintViewModel(env.Service, env.Api, () => Task.FromResult(5L));
        vm.Start(trial: false);
        vm.SetAmount(10_000);
        Assert.Null(vm.ReceiveShortfallSats);
    }

    [Fact]
    public async Task TheTrial_GetsItsReceiveAmountToo()
    {
        var vm = await WalletWith(0.01m, trial: true);
        Assert.False(vm.Quote!.FundsCover);
        Assert.NotNull(vm.ReceiveShortfallSats);
    }

    [Fact]
    public void ReceiveFor_ARealMint_CarriesTheAmountAndTheMint() =>
        Assert.Equal("/receive?amount=1275000&mint=2500&tier=3", DigiDollarMintRoutes.ReceiveFor(1_275_000 * Dgb, 250_000, 3, trial: false));

    [Fact]
    public void ReceiveFor_TheTrial_SaysSo() =>
        Assert.Equal("/receive?amount=42&trial=1", DigiDollarMintRoutes.ReceiveFor(42 * Dgb, 1_000, 0, trial: true));

    [Fact]
    public void ReceiveFor_AboveTheRequestMaximum_IsPlainReceive() =>
        Assert.Equal("/receive", DigiDollarMintRoutes.ReceiveFor(21_000_000_001 * Dgb, 250_000, 3, trial: false));

    [Fact]
    public void ReceiveFor_Nothing_IsPlainReceive() =>
        Assert.Equal("/receive", DigiDollarMintRoutes.ReceiveFor(0, 250_000, 3, trial: false));

    [Fact]
    public void LockStep_RoundTrips()
    {
        var path = DigiDollarMintRoutes.LockStep(250_050, 4);
        Assert.Equal("/digidollar/mint?step=lock&amount=2500.5&tier=4", path);
        Assert.Equal((250_050L, 4), DigiDollarMintRoutes.LockStepFromQuery("2500.5", "4"));
    }

    [Theory]
    [InlineData("2500", "0")]
    [InlineData("2500", "10")]
    [InlineData("2500", "x")]
    [InlineData("2500", null)]
    [InlineData("50", "3")]       // under $100
    [InlineData("100001", "3")]   // over $100,000
    [InlineData("12.345", "3")]   // a fraction of a cent
    [InlineData("abc", "3")]
    [InlineData(null, "3")]
    public void LockStepFromQuery_RejectsBadValues(string? amount, string? tier) =>
        Assert.Null(DigiDollarMintRoutes.LockStepFromQuery(amount, tier));

    // ---------- US4: the 10-year line ----------

    [Fact]
    public async Task TheLongestLocksNeed_IsItsTileEstimatePlusTheFee()
    {
        var vm = await WalletWith(0.30m);
        Assert.Equal(vm.EstimateCollateralSats(TierAt(9))!.Value + vm.Quote!.FeeSats, vm.LongestLockNeedSats);
        Assert.Equal(vm.LongestLockNeedSats - vm.AvailableSats, vm.LongestLockMoreSats);
    }

    [Fact]
    public async Task TheLine_Shows_WhenNoTileIsCovered_AndNotAt10Years()
    {
        var vm = await WalletWith(0.30m);
        Assert.True(vm.NoTileCovered);
        Assert.True(vm.ShowsLongestLock);

        vm.SetTier(9);
        await vm.QuoteAsync();
        Assert.False(vm.ShowsLongestLock); // the picked lock's shortfall is already that figure
    }

    [Fact]
    public async Task TheLine_Hides_WhenAnyTileIsCovered()
    {
        Assert.False((await WalletWith(0.99m)).ShowsLongestLock);
        Assert.False((await WalletWith(1.5m)).ShowsLongestLock);
    }

    [Fact]
    public async Task TheLine_FollowsTheTiles_NotTheLongerLockMargin()
    {
        // DGB just over the 10-year tile's need but under it plus the 2% margin: the tile reads Covered, so no line,
        // although no longer lock is offered (spec 043 FR-012, analysis F1).
        var vm = await WalletWith(0.30m);
        var need = vm.LongestLockNeedSats!.Value;
        var probe = new MintTestEnv();
        probe.Fees.Add(1, MintTestEnv.Whale);
        var env = new MintTestEnv();
        var have = need + need / 200; // +0.5%
        env.Fees.Add(1, have);
        var edge = new DigiDollarMintViewModel(env.Service, env.Api, () => Task.FromResult(have));
        edge.Start(trial: false);
        edge.SetAmount(10_000);
        await edge.QuoteAsync();

        Assert.False(edge.EstimateShort(TierAt(9)));
        Assert.True(edge.AmountIsPreviewOnly); // spec 042's margin finds no covering lock
        Assert.False(edge.NoTileCovered);
        Assert.False(edge.ShowsLongestLock);
    }

    [Fact]
    public async Task TheTrial_HasNoLine()
    {
        var vm = await WalletWith(0.01m, trial: true);
        Assert.False(vm.ShowsLongestLock);
    }
}
