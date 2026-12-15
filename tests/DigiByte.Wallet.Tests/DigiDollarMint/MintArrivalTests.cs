using DigiByte.Crypto.DigiDollar;
using DigiByte.Wallet.Models;
using DigiByte.Web.Services;
using Xunit;

namespace DigiByte.Wallet.Tests.DigiDollarMint;

/// <summary>Spec 044 US1: the Mint screen while DGB is on its way — the states, the 10-minute hint, the watch, the tiles.</summary>
public class MintArrivalTests
{
    private const long Dgb = 100_000_000;

    /// <summary>A wallet whose confirmed DGB, DGB on its way and clock the test moves.</summary>
    private sealed class Wallet
    {
        public MintTestEnv Env { get; } = new();
        public long Balance;
        public long? Arriving = 0;
        public bool IncomingFails;
        public DateTimeOffset Now = MintTestEnv.Start;
        public string Key = "w1|testnet";
        public Action? DuringIncomingRead;
        public DigiDollarMintViewModel Vm = null!;
        public long Full;

        /// <summary>Confirmed DGB grows: the coin the quote can spend and the balance the screen reads.</summary>
        public void Confirm(long sats, int n = 2)
        {
            Env.Fees.Add(n, sats);
            Balance += sats;
        }
    }

    /// <summary>The cost of $100 at <paramref name="tier"/>, the way the quote counts it.</summary>
    private static async Task<long> FullCost(int tier)
    {
        var probe = new MintTestEnv();
        probe.Fees.Add(1, MintTestEnv.Whale);
        return Assert.IsType<QuoteResult.Quoted>(await probe.Service.GetQuoteAsync(10_000, tier)).Quote.TotalSats;
    }

    /// <summary>A wallet holding <paramref name="fraction"/> of what $100 costs, quoted (30 days, or the trial).</summary>
    private static async Task<Wallet> Short(decimal fraction, bool trial = false, long extraBalance = 0)
    {
        var w = new Wallet { Full = await FullCost(trial ? 0 : 1) };
        var have = (long)(w.Full * fraction);
        w.Env.Fees.Add(1, have);
        w.Balance = have + extraBalance;
        w.Vm = new DigiDollarMintViewModel(w.Env.Service, w.Env.Api, () => Task.FromResult(w.Balance), () => w.Now, () => w.Key,
            incomingUnconfirmed: () =>
            {
                w.DuringIncomingRead?.Invoke();
                return w.IncomingFails ? throw new InvalidOperationException("test: history unreadable") : Task.FromResult(w.Arriving);
            });
        w.Vm.FollowWallet();
        w.Vm.Start(trial);
        if (!trial) w.Vm.SetAmount(10_000);
        await w.Vm.QuoteAsync();
        Assert.False(w.Vm.Quote!.FundsCover);
        return w;
    }

    private static LockTier TierAt(int index) => DigiDollarConsensus.TierByIndex(index)!;

    private static long ReceiveFor(long sats) => (long)Math.Ceiling(sats * 1.02m / Dgb) * Dgb;

    // ---------- T007: the states ----------

    [Fact]
    public async Task NothingOnItsWay_IsNone()
    {
        var w = await Short(0.5m);
        await w.Vm.ArrivalTickAsync();
        Assert.Equal(0, w.Vm.ArrivingSats);
        Assert.Equal(DdArrivalState.None, w.Vm.ArrivalState);
    }

    [Fact]
    public async Task BeforeAnyRead_IsNone()
    {
        var w = await Short(0.5m);
        Assert.Null(w.Vm.ArrivingSats);
        Assert.Equal(DdArrivalState.None, w.Vm.ArrivalState);
    }

    [Fact]
    public async Task EnoughOnItsWay_Covers_AndAsksForNothingMore()
    {
        var w = await Short(0.5m);
        w.Arriving = w.Vm.Quote!.ShortfallSats;
        await w.Vm.ArrivalTickAsync();
        Assert.Equal(DdArrivalState.Covers, w.Vm.ArrivalState);
        Assert.Null(w.Vm.ReceiveShortfallSats);
        Assert.Null(w.Vm.RemainingShortfallSats);
        Assert.Null(w.Vm.ShortfallUsdCents);
        Assert.Null(w.Vm.MintInsteadCents);
        Assert.True(w.Vm.OffersChangeAmount); // "Change amount" stays
    }

    [Fact]
    public async Task SomeOnItsWay_IsPartly_AndAsksForTheRest()
    {
        var w = await Short(0.2m);
        var q = w.Vm.Quote!;
        var arriving = q.ShortfallSats / 3;
        w.Arriving = arriving;
        await w.Vm.ArrivalTickAsync();
        Assert.Equal(DdArrivalState.Partly, w.Vm.ArrivalState);
        var rest = q.ShortfallSats - arriving;
        Assert.Equal(rest, w.Vm.RemainingShortfallSats);
        Assert.Equal(ReceiveFor(rest), w.Vm.ReceiveShortfallSats);
        Assert.Equal((long)Math.Ceiling(rest * (decimal)q.PriceMicroUsd / 1_000_000_000_000m), w.Vm.ShortfallUsdCents);
    }

    [Fact]
    public async Task Partly_KeepsEveryConfirmedOnlyFigure()
    {
        var w = await Short(0.2m);
        var before = (w.Vm.AvailableSats, w.Vm.MintInsteadCents, w.Vm.LongestLockMoreSats, w.Vm.Quote!.FundsCover);
        w.Arriving = w.Vm.Quote!.ShortfallSats / 3;
        await w.Vm.ArrivalTickAsync();
        Assert.Equal(before, (w.Vm.AvailableSats, w.Vm.MintInsteadCents, w.Vm.LongestLockMoreSats, w.Vm.Quote!.FundsCover));
    }

    [Fact]
    public async Task ACoveringQuote_IsNone_WhateverIsOnItsWay()
    {
        var w = await Short(0.5m);
        w.Confirm(w.Full);
        w.Arriving = 5 * Dgb;
        await w.Vm.QuoteAsync();
        await w.Vm.ArrivalTickAsync();
        Assert.True(w.Vm.Quote!.FundsCover);
        Assert.Equal(DdArrivalState.None, w.Vm.ArrivalState);
    }

    [Fact]
    public async Task TheTrial_Covers_Too()
    {
        var w = await Short(0.5m, trial: true);
        w.Arriving = w.Vm.Quote!.ShortfallSats;
        await w.Vm.ArrivalTickAsync();
        Assert.Equal(DdArrivalState.Covers, w.Vm.ArrivalState);
    }

    [Fact]
    public async Task TakesLong_From10Minutes_AfterItWasFirstSeen()
    {
        var w = await Short(0.5m);
        w.Arriving = w.Vm.Quote!.ShortfallSats;
        await w.Vm.ArrivalTickAsync();
        Assert.Equal(MintTestEnv.Start, w.Vm.ArrivingSince);
        w.Now = MintTestEnv.Start + TimeSpan.FromMinutes(9) + TimeSpan.FromSeconds(59);
        await w.Vm.ArrivalTickAsync();
        Assert.False(w.Vm.TakesLong);
        w.Now = MintTestEnv.Start + TimeSpan.FromMinutes(10);
        Assert.True(w.Vm.TakesLong);
    }

    [Fact]
    public async Task TakesLong_Clears_WhenNothingIsOnItsWayAnyMore()
    {
        var w = await Short(0.5m);
        w.Arriving = w.Vm.Quote!.ShortfallSats;
        await w.Vm.ArrivalTickAsync();
        w.Now += TimeSpan.FromMinutes(11);
        w.Arriving = 0;
        await w.Vm.ArrivalTickAsync();
        Assert.Null(w.Vm.ArrivingSince);
        Assert.False(w.Vm.TakesLong);
    }

    [Fact]
    public async Task ArrivingCovers_OnlyAShortTile_ThatTheArrivingDgbWouldCover()
    {
        var w = await Short(0.5m);
        var picked = TierAt(w.Vm.Quote!.Tier);
        Assert.False(w.Vm.ArrivingCovers(picked)); // nothing read yet
        w.Arriving = w.Vm.Quote!.ShortfallSats;
        await w.Vm.ArrivalTickAsync();
        Assert.True(w.Vm.ArrivingCovers(picked));
        foreach (var t in Enumerable.Range(1, 9).Select(TierAt).Where(t => t.Index != picked.Index && !w.Vm.EstimateShort(t)))
            Assert.False(w.Vm.ArrivingCovers(t)); // already covered: "Covered", never "Arriving"
    }

    [Fact]
    public async Task ArrivingCovers_NotWhenItIsTooLittle()
    {
        var w = await Short(0.2m);
        w.Arriving = 1 * Dgb;
        await w.Vm.ArrivalTickAsync();
        Assert.False(w.Vm.ArrivingCovers(TierAt(w.Vm.Quote!.Tier)));
    }

    [Fact]
    public async Task UnderNext_SaysWaiting_WhenEnoughIsOnItsWay()
    {
        var w = await Short(0.5m);
        Assert.Equal("dd.mint.lock.nextReason", w.Vm.LockNextReasonKey);
        w.Arriving = w.Vm.Quote!.ShortfallSats / 3;
        await w.Vm.ArrivalTickAsync();
        Assert.Equal("dd.mint.lock.nextReason", w.Vm.LockNextReasonKey); // part of it: still short
        w.Arriving = w.Vm.Quote!.ShortfallSats;
        await w.Vm.ArrivalTickAsync();
        Assert.Equal("dd.mint.lock.nextWaiting", w.Vm.LockNextReasonKey);
    }

    [Fact]
    public async Task UnderNext_SaysNothing_WhenCovered()
    {
        var w = await Short(0.5m);
        w.Confirm(w.Full);
        await w.Vm.QuoteAsync();
        Assert.Null(w.Vm.LockNextReasonKey);
    }

    // ---------- T008: the watch ----------

    [Fact]
    public async Task ATick_WithTheSameBalance_DoesNotQuoteAgain()
    {
        var w = await Short(0.5m);
        w.Env.Fees.Add(2, w.Full); // a fresh quote would cover: it must not be asked for
        w.Arriving = 3 * Dgb;
        Assert.False(await w.Vm.ArrivalTickAsync());
        Assert.False(w.Vm.Quote!.FundsCover);
        Assert.Equal(3 * Dgb, w.Vm.ArrivingSats);
    }

    [Fact]
    public async Task ATick_DoesNotQuoteAgain_WhenOnlyHeldDgbMakesTheBalanceHigherThanTheQuote()
    {
        var w = await Short(0.5m, extraBalance: 40 * Dgb); // the balance counts DGB the quote leaves out
        Assert.True(w.Balance > w.Vm.Quote!.AvailableSats);
        w.Env.Fees.Add(2, w.Full);
        Assert.False(await w.Vm.ArrivalTickAsync());
        Assert.False(w.Vm.Quote!.FundsCover);
    }

    [Fact]
    public async Task ATick_QuotesAgain_WhenConfirmedDgbGrew()
    {
        var w = await Short(0.5m);
        w.Confirm(w.Full);
        Assert.True(await w.Vm.ArrivalTickAsync());
        Assert.True(w.Vm.Quote!.FundsCover);
        Assert.False(await w.Vm.ArrivalTickAsync()); // once: the new quote is the new starting point
    }

    [Fact]
    public async Task Confirmed_AfterArrivingDgbWasSeen_SaysYouCanMintNow()
    {
        var w = await Short(0.5m);
        var shortfall = w.Vm.Quote!.ShortfallSats;
        w.Arriving = shortfall;
        await w.Vm.ArrivalTickAsync();
        w.Arriving = 0;
        w.Confirm(w.Full);
        await w.Vm.ArrivalTickAsync();
        Assert.True(w.Vm.Quote!.FundsCover);
        Assert.True(w.Vm.JustConfirmed);
        Assert.Equal(DdArrivalState.None, w.Vm.ArrivalState);
    }

    [Fact]
    public async Task Confirmed_WithoutArrivingDgbSeen_SaysNothingNew()
    {
        var w = await Short(0.5m);
        w.Confirm(w.Full);
        await w.Vm.ArrivalTickAsync();
        Assert.False(w.Vm.JustConfirmed);
    }

    [Fact]
    public async Task WhileTheFreshQuoteIsOnItsWay_TheNoticeKeepsWaiting()
    {
        var w = await Short(0.5m);
        w.Arriving = w.Vm.Quote!.ShortfallSats;
        await w.Vm.ArrivalTickAsync();
        w.Arriving = 0;
        w.Confirm(w.Full);
        var whileQuoting = new List<DdArrivalState>();
        w.Vm.Changed += () => { if (w.Vm.Quoting) whileQuoting.Add(w.Vm.ArrivalState); };
        await w.Vm.ArrivalTickAsync();
        Assert.NotEmpty(whileQuoting);
        Assert.All(whileQuoting, s => Assert.Equal(DdArrivalState.Covers, s));
    }

    public static TheoryData<string> Clearers => new() { "tier", "amount", "start", "leave" };

    [Theory]
    [MemberData(nameof(Clearers))]
    public async Task YouCanMintNow_Clears(string how)
    {
        var w = await Short(0.5m);
        w.Arriving = w.Vm.Quote!.ShortfallSats;
        await w.Vm.ArrivalTickAsync();
        w.Arriving = 0;
        w.Confirm(w.Full);
        await w.Vm.ArrivalTickAsync();
        Assert.True(w.Vm.JustConfirmed);
        switch (how)
        {
            case "tier": w.Vm.SetTier(5); break;
            case "amount": w.Vm.SetAmount(20_000); break;
            case "start": w.Vm.Start(trial: false); break;
            default: w.Vm.LeaveStep(); break;
        }
        Assert.False(w.Vm.JustConfirmed);
    }

    [Fact]
    public async Task LeavingTheStep_RestartsTheTenMinuteClock()
    {
        var w = await Short(0.5m);
        w.Arriving = w.Vm.Quote!.ShortfallSats;
        await w.Vm.ArrivalTickAsync();
        w.Now += TimeSpan.FromMinutes(20);
        w.Vm.LeaveStep();
        Assert.Null(w.Vm.ArrivingSince);
        Assert.False(w.Vm.TakesLong);
        await w.Vm.ArrivalTickAsync(); // a later visit: counted from now
        Assert.Equal(w.Now, w.Vm.ArrivingSince);
        Assert.False(w.Vm.TakesLong);
    }

    [Fact]
    public async Task AFailedRead_KeepsWhatWasKnown()
    {
        var w = await Short(0.5m);
        w.Arriving = 4 * Dgb;
        await w.Vm.ArrivalTickAsync();
        w.IncomingFails = true;
        await w.Vm.ArrivalTickAsync();
        Assert.Equal(4 * Dgb, w.Vm.ArrivingSats);
    }

    [Fact]
    public async Task AWalletSwitch_MidTick_ChangesNothing()
    {
        var w = await Short(0.5m);
        w.Arriving = 4 * Dgb;
        w.DuringIncomingRead = () => { w.Key = "w2|testnet"; w.Vm.FollowWallet(); };
        await w.Vm.ArrivalTickAsync();
        Assert.Null(w.Vm.ArrivingSats);
        Assert.Equal(DdArrivalState.None, w.Vm.ArrivalState);
    }

    [Fact]
    public async Task WithoutAHistoryRead_TheWatchDoesNothing()
    {
        var env = new MintTestEnv();
        env.Fees.Add(1, 10 * Dgb);
        var vm = new DigiDollarMintViewModel(env.Service, env.Api, () => Task.FromResult(10 * Dgb));
        vm.Start(trial: false);
        vm.SetAmount(10_000);
        await vm.QuoteAsync();
        Assert.False(await vm.ArrivalTickAsync());
        Assert.Null(vm.ArrivingSats);
    }

    [Fact]
    public void TheDemo_NeverSaysArriving() =>
        Assert.False(new DemoMintDisplay(DigiDollarGuideMath.Mint(10_000, 4, 150, DigiDollarGuideMath.SamplePriceMicroUsd),
            System.Globalization.CultureInfo.InvariantCulture).ArrivingCovers(TierAt(1)));
}
