using System.Reflection;
using DigiByte.Crypto.DigiDollar;
using DigiByte.Wallet.Models;
using DigiByte.Wallet.Services;
using DigiByte.Wallet.Services.DigiDollarMint;
using NBitcoin;

namespace DigiByte.Wallet.Tests.DigiDollarMint;

/// <summary>T048 (US5): what a redeem will do, before anything is signed (spec 016 FR-023–026, research R8).</summary>
public class RedeemPlannerTests
{
    [Fact]
    public async Task Prepare_ReportsBurnFeeCollateralAndHeight_AndSignsAndSavesNothing()
    {
        var rc = await RedeemFixture.UnlockableAsync();
        var broadcasts = rc.Env.Api.Broadcasts.Count;

        var p = await rc.PrepareAsync();

        Assert.Equal(rc.Key, p.Vault);
        Assert.Equal(10_000, p.BurnCents);
        Assert.Equal(10_000, p.RequiredBurnCents);
        Assert.Equal(0, p.ExtraBurnCents);
        Assert.False(p.Emergency);
        Assert.Equal(10_000, p.ErrRatioBps);
        Assert.Equal(300, p.Health);
        Assert.True(p.FeeSats >= DigiDollarConsensus.MinDdTxFee); // 35,000,000 sat/kB, floored at 0.1 DGB
        Assert.Equal(rc.Attempt.CollateralSats, p.CollateralReturnSats);
        Assert.Equal(0, p.DdChangeCents);
        Assert.Equal(rc.Attempt.UnlockHeight, p.ComputedAtHeight);
        Assert.Equal(new RedeemFeeInput(new string('f', 63) + "9", 0, RedeemFixture.FeeCoinSats), Assert.Single(p.FeeInputs));
        Assert.Contains((rc.Attempt.Txid, 0), rc.Env.Api.NeedsCalls);
        Assert.Equal(broadcasts, rc.Env.Api.Broadcasts.Count);
        Assert.Empty((await rc.Env.SavedAsync()).PendingRedeems);
        Assert.Empty(rc.Env.Fees.FreshScripts); // no change index is spent on a preview
    }

    [Fact]
    public async Task BelowFullHealth_IsAnEmergencyRedeem_WithTheLargerBurn()
    {
        var rc = await RedeemFixture.UnlockableAsync([20_000], health: 87);

        var p = await rc.PrepareAsync();

        Assert.True(p.Emergency);
        Assert.Equal(8_500, p.ErrRatioBps);
        Assert.Equal(87, p.Health);
        Assert.Equal(11_765, p.RequiredBurnCents); // ceil(10000 × 10000 / 8500)
        Assert.Equal(11_765, p.BurnCents);
        Assert.Equal(8_235, p.DdChangeCents);
    }

    [Theory]
    [InlineData("not_unlocked", MintRefusalReason.NotUnlocked)]
    [InlineData("redeemed", MintRefusalReason.Redeemed)]
    [InlineData("redeem_pending", MintRefusalReason.RedeemPending)]
    [InlineData("not_mined", MintRefusalReason.NotMined)]
    [InlineData("err_unavailable", MintRefusalReason.EmergencyRatioUnavailable)]
    public async Task WhenTheNodeSaysItCantBeRedeemed_ItIsRefusedWithTheReason(string reason, MintRefusalReason expected)
    {
        var rc = await RedeemFixture.UnlockableAsync();
        rc.SetNeeds(300, canRedeem: false, reason: reason);

        var r = Assert.IsType<RedeemPrepResult.Refused>(await rc.Env.Service.PrepareRedeemAsync(rc.Key));

        Assert.Equal(expected, r.Refusal.Reason);
    }

    [Fact]
    public async Task AVaultTheNodeDoesNotKnow_IsNotMined()
    {
        var rc = await RedeemFixture.UnlockableAsync();
        rc.Env.Api.Needs.Clear(); // the fake answers 404 vault_not_found

        var r = Assert.IsType<RedeemPrepResult.Refused>(await rc.Env.Service.PrepareRedeemAsync(rc.Key));

        Assert.Equal(MintRefusalReason.NotMined, r.Refusal.Reason);
        var unknown = Assert.IsType<RedeemPrepResult.Refused>(await rc.Env.Service.PrepareRedeemAsync(new VaultKey(new string('e', 64), 0)));
        Assert.Equal(MintRefusalReason.NotMined, unknown.Refusal.Reason);
    }

    [Theory]
    [InlineData(300, 10_001L, null)] // the burn disagrees with the calculator at full health
    [InlineData(87, 11_111L, null)] // ... and at 87%
    [InlineData(87, null, 9_000)] // the ratio doesn't match the health band
    public async Task ABurnThatDisagreesWithTheCalculator_IsRefused(int health, long? burn, int? ratio)
    {
        var rc = await RedeemFixture.UnlockableAsync([20_000], health);
        rc.SetNeeds(health, burn: burn, ratio: ratio);

        var r = Assert.IsType<RedeemPrepResult.Refused>(await rc.Env.Service.PrepareRedeemAsync(rc.Key));

        Assert.Equal(MintRefusalReason.BurnMismatch, r.Refusal.Reason);
    }

    [Fact]
    public async Task TooLittleDigiDollar_IsRefusedWithTheShortfall()
    {
        var rc = await RedeemFixture.UnlockableAsync([6_000]);

        var r = Assert.IsType<RedeemPrepResult.Refused>(await rc.Env.Service.PrepareRedeemAsync(rc.Key));

        Assert.Equal(MintRefusalReason.InsufficientDd, r.Refusal.Reason);
        Assert.Equal(4_000, r.Refusal.ShortfallCents);
        // The screen explains an emergency shortfall from these: what the redeem needs, and the health it was read at.
        Assert.Equal(10_000, r.Refusal.RequiredCents);
        Assert.NotNull(r.Refusal.Health);
    }

    [Fact]
    public async Task UnconfirmedOrHeldDigiDollar_IsNotBurned()
    {
        var rc = await RedeemFixture.UnlockableAsync();
        rc.Env.Api.Utxos[rc.OwnerAddress] = [rc.Dd(0, 10_000, confirmations: 0), rc.Dd(1, 10_000)];
        await rc.Env.ChangeStateAsync(s => s with
        {
            PendingSends =
            [
                new PendingDdSend
                {
                    Txid = new string('8', 64), RawTxHex = "00", Recipient = "x", AmountCents = 1, FeeSats = 1, Status = DdTxStatus.Pending,
                    SubmittedAt = MintTestEnv.Start, SpentOutpoints = [new DdOutpoint(rc.Dd(1, 0).Txid, 1)],
                },
            ],
        });

        var r = Assert.IsType<RedeemPrepResult.Refused>(await rc.Env.Service.PrepareRedeemAsync(rc.Key));

        Assert.Equal(MintRefusalReason.InsufficientDd, r.Refusal.Reason);
    }

    [Fact]
    public async Task NoConfirmedUnreservedDgb_IsNoFeeCoins_TheCollateralCannotPayIt()
    {
        var rc = await RedeemFixture.UnlockableAsync();
        rc.Env.Fees.Utxos.Clear();
        rc.Env.Fees.AddUnconfirmed(3, RedeemFixture.FeeCoinSats);

        var r = Assert.IsType<RedeemPrepResult.Refused>(await rc.Env.Service.PrepareRedeemAsync(rc.Key));

        Assert.Equal(MintRefusalReason.NoFeeCoins, r.Refusal.Reason);
    }

    /// <summary>DGB that couldn't be read is not "no DGB for the fee": the redeem waits for the network.</summary>
    [Fact]
    public async Task AFailedDgbRead_IsUnavailable_NotNoFeeCoins()
    {
        var rc = await RedeemFixture.UnlockableAsync();
        rc.Env.Fees.ReadFails = true;

        var r = Assert.IsType<RedeemPrepResult.Unavailable>(await rc.Env.Service.PrepareRedeemAsync(rc.Key));

        Assert.Equal(MintUnavailableKind.Unreachable, r.Cause.Kind);
    }

    [Fact]
    public async Task ARemainderUnder100Cents_IsBurnedToo_AndReported()
    {
        var rc = await RedeemFixture.UnlockableAsync([10_050]);

        var p = await rc.PrepareAsync();

        Assert.Equal(10_050, p.BurnCents);
        Assert.Equal(50, p.ExtraBurnCents);
        Assert.Equal(0, p.DdChangeCents);
    }

    [Fact]
    public async Task ReadsThatFail_AreUnavailable()
    {
        var rc = await RedeemFixture.UnlockableAsync();
        rc.Env.Api.ReadsDown = MintUnavailable.NodeSyncing;

        var r = Assert.IsType<RedeemPrepResult.Unavailable>(await rc.Env.Service.PrepareRedeemAsync(rc.Key));

        Assert.Equal(MintUnavailable.NodeSyncing, r.Cause);
    }

    [Fact]
    public async Task ALockedWallet_IsNotSupported()
    {
        var env = new MintTestEnv(new FakeSessionProvider());

        var r = Assert.IsType<RedeemPrepResult.Refused>(await env.Service.PrepareRedeemAsync(new VaultKey(new string('a', 64), 0)));

        Assert.Equal(MintRefusalReason.WalletNotSupported, r.Refusal.Reason);
    }

    [Fact]
    public void NoPublicCall_TakesADestination()
    {
        var allowed = new[] { typeof(VaultKey), typeof(PreparedRedeem), typeof(CancellationToken) };
        foreach (var m in typeof(IDigiDollarMintService).GetMethods().Where(m => m.Name.Contains("Redeem")))
            Assert.All(m.GetParameters(), p => Assert.Contains(p.ParameterType, allowed));
        Assert.DoesNotContain(typeof(PreparedRedeem).GetProperties(),
            p => p.PropertyType == typeof(BitcoinAddress) || p.PropertyType == typeof(Script) || p.Name.Contains("Destination"));
    }

    // ------------------------------------------------------------------ choosing the DigiDollar

    private static DigiDollarUtxo U(int n, long cents) => new($"{n:x4}".PadLeft(64, 'd'), 1, "a", cents, "5120", 0, 10);

    [Fact]
    public void Select_LargestFirst()
    {
        var pick = RedeemPlanner.SelectDd([U(0, 3_000), U(1, 8_000), U(2, 5_000)], 10_000, 100, out _)!;

        Assert.Equal([8_000L, 5_000L], pick.Inputs.Select(u => u.AmountCents));
        Assert.Equal(3_000, pick.ChangeCents);
        Assert.Equal(0, pick.ExtraBurnCents);
    }

    [Fact]
    public void Select_PrefersAnExactOutput()
    {
        var pick = RedeemPlanner.SelectDd([U(0, 12_000), U(1, 10_000)], 10_000, 100, out _)!;

        Assert.Equal(10_000, Assert.Single(pick.Inputs).AmountCents);
        Assert.Equal(0, pick.ChangeCents);
    }

    [Fact]
    public void Select_AddsAnOutputToLiftSmallChangeTo100()
    {
        var pick = RedeemPlanner.SelectDd([U(0, 10_050), U(1, 70), U(2, 40)], 10_000, 100, out _)!;

        Assert.Equal([10_050L, 70L], pick.Inputs.Select(u => u.AmountCents));
        Assert.Equal(120, pick.ChangeCents);
        Assert.Equal(0, pick.ExtraBurnCents);
    }

    [Fact]
    public void Select_BurnsARemainderItCannotLift()
    {
        var pick = RedeemPlanner.SelectDd([U(0, 10_050), U(1, 20)], 10_000, 100, out _)!;

        Assert.Equal(10_050, Assert.Single(pick.Inputs).AmountCents);
        Assert.Equal(50, pick.ExtraBurnCents);
        Assert.Equal(0, pick.ChangeCents);
    }

    [Fact]
    public void Select_ShortReportsTheShortfall()
    {
        Assert.Null(RedeemPlanner.SelectDd([U(0, 4_000), U(1, 2_000)], 10_000, 100, out var shortfall));
        Assert.Equal(4_000, shortfall);
    }
}
