using DigiByte.Crypto.DigiDollar;
using DigiByte.Web.Services;
using Xunit;

namespace DigiByte.Wallet.Tests.DigiDollarGuide;

/// <summary>
/// Spec 040 T004: the guide's worked examples come from Core's own arithmetic (contracts/guide-math.md invariants 1–10), so the
/// guide can never teach a figure the real mint or redeem would not produce.
/// </summary>
public class GuideMathTests
{
    private static readonly int[] HealthEdges = [80, 99, 100, 109, 110, 119, 120, 149, 150, 200];

    private static readonly long[] Prices = [1_000, DigiDollarGuideMath.SamplePriceMicroUsd, 125_000];

    public static IEnumerable<object[]> TierHealthPrice() =>
        from t in Enumerable.Range(0, 10)
        from h in HealthEdges
        from p in Prices
        select new object[] { t, h, p };

    // 1, 2, 3
    [Theory]
    [MemberData(nameof(TierHealthPrice))]
    public void Mint_AgreesWithCore(int tierIndex, int health, long price)
    {
        var tier = DigiDollarConsensus.TierByIndex(tierIndex)!;
        var ex = DigiDollarGuideMath.Mint(100_000, tierIndex, health, price);

        Assert.True(ex.IsValid);
        Assert.Equal(CollateralCalculator.RequiredSats(100_000, tier, health, price), ex.MinimumSats);
        Assert.Equal(CollateralCalculator.WithWalletMargin(ex.MinimumSats), ex.WalletSats);
        Assert.Equal(CollateralCalculator.EffectiveRatio(tier, health), ex.EffectiveRatioPercent);
        Assert.Equal(CollateralCalculator.FactorBps(health), ex.FactorBps);
        Assert.Equal(DigiDollarConsensus.MinDdTxFee, ex.FeeSats);
        Assert.Equal(ex.WalletSats + DigiDollarConsensus.MinDdTxFee, ex.TotalSats);
        Assert.Equal(DigiDollarConsensus.UnlockHeight(DigiDollarGuideMath.SampleTipHeight, tier), ex.UnlockHeight);
        Assert.Equal(DigiDollarConsensus.MintLockConfirmationBufferBlocks, ex.BufferBlocks);
        Assert.Equal(tier.LockBlocks, ex.LockBlocks);
        Assert.Equal(tier.RatioPercent, ex.RatioPercent);
    }

    [Fact]
    public void LockDays_AreTheLockBlocksAtFifteenSecondsEach()
    {
        var year = DigiDollarGuideMath.Mint(10_000, 4, 150, DigiDollarGuideMath.SamplePriceMicroUsd);
        Assert.Equal(365, year.LockDays);
        var month = DigiDollarGuideMath.Mint(10_000, 1, 150, DigiDollarGuideMath.SamplePriceMicroUsd);
        Assert.Equal(30, month.LockDays);
    }

    // 4
    [Fact]
    public void Redeem_AgreesWithCore_ForEveryHealth_AndNeverPassesTheCap()
    {
        foreach (var p in new long[] { 10_000, 12_345, 10_000_000 })
            for (var h = 0; h <= 200; h++)
            {
                var ex = DigiDollarGuideMath.Redeem(p, h);
                Assert.Equal(EmergencyBurnCalculator.Required(p, h), ex.RequiredBurnCents);
                Assert.Equal(EmergencyBurnCalculator.RatioBps(h), ex.RatioBps);
                Assert.Equal(EmergencyBurnCalculator.Cap(p), ex.CapCents);
                Assert.True(ex.RequiredBurnCents <= ex.CapCents);
                Assert.Equal(h < 100, ex.Emergency);
                Assert.Equal(ex.RequiredBurnCents - p, ex.ExtraCents);
                Assert.Equal(DigiDollarConsensus.MinDdTxFee, ex.FeeSats);
            }
    }

    // 5
    [Theory]
    [InlineData(80, 12_500)]
    [InlineData(97, 10_527)]
    [InlineData(100, 10_000)]
    public void Redeem_WorkedExamples(int health, long burn) =>
        Assert.Equal(burn, DigiDollarGuideMath.Redeem(10_000, health).RequiredBurnCents);

    // 6
    [Theory]
    [InlineData(9_999, 4, 150, "amount_range")]
    [InlineData(10_000_001, 4, 150, "amount_range")]
    [InlineData(10_000, -1, 150, "tier")]
    [InlineData(10_000, 10, 150, "tier")]
    [InlineData(10_000, 4, -1, "health")]
    [InlineData(10_000, 4, 30_001, "health")]
    public void Mint_OutOfRange_IsInvalid_WithNoFigures(long cents, int tier, int health, string reason)
    {
        var ex = DigiDollarGuideMath.Mint(cents, tier, health, DigiDollarGuideMath.SamplePriceMicroUsd);
        Assert.False(ex.IsValid);
        Assert.Equal(reason, ex.InvalidReason);
        Assert.Equal(0, ex.MinimumSats);
        Assert.Equal(0, ex.WalletSats);
        Assert.Equal(0, ex.TotalSats);
    }

    [Fact]
    public void Mint_WithNoPrice_IsInvalid()
    {
        var ex = DigiDollarGuideMath.Mint(10_000, 4, 150, 0);
        Assert.False(ex.IsValid);
        Assert.Equal("price", ex.InvalidReason);
    }

    // 7
    [Fact]
    public void HealthFactorBands_AgreeWithCore_AtEveryEdge()
    {
        var bands = DigiDollarGuideMath.HealthFactorBands();
        Assert.Equal(4, bands.Count);
        foreach (var (from, to, bps) in bands)
        {
            Assert.Equal(CollateralCalculator.FactorBps(from), bps);
            Assert.Equal(CollateralCalculator.FactorBps(to), bps);
        }
        Assert.Equal([10_000, 12_500, 15_000, 20_000], bands.Select(b => b.FactorBps));
        Assert.Equal(150, bands[0].FromHealth);
        Assert.Equal(109, bands[3].ToHealth);
    }

    [Fact]
    public void EmergencyBands_AgreeWithCore_AtEveryEdge()
    {
        var bands = DigiDollarGuideMath.EmergencyBands();
        Assert.Equal(5, bands.Count);
        foreach (var (from, to, bps) in bands)
        {
            Assert.Equal(EmergencyBurnCalculator.RatioBps(from), bps);
            Assert.Equal(EmergencyBurnCalculator.RatioBps(to), bps);
        }
        Assert.Equal([10_000, 9_500, 9_000, 8_500, 8_000], bands.Select(b => b.RatioBps));
    }

    // 8
    [Fact]
    public void StandardTiers_AreCoresTiersWithoutTheTrial()
    {
        var tiers = DigiDollarGuideMath.StandardTiers();
        Assert.Equal(DigiDollarConsensus.AllTiers.Where(t => t.Index > 0), tiers);
        Assert.Equal([500, 400, 350, 300, 275, 250, 225, 212, 200], tiers.Select(t => t.RatioPercent));
        Assert.Equal(0, DigiDollarGuideMath.TrialTier().Index);
        Assert.Equal(1000, DigiDollarGuideMath.TrialTier().RatioPercent);
    }

    // 9
    [Fact]
    public void DefaultExample_AtTheSamplePrice_MatchesCore()
    {
        var tier = DigiDollarConsensus.TierByIndex(DigiDollarGuideMath.DefaultTier)!;
        var ex = DigiDollarGuideMath.Mint(DigiDollarGuideMath.DefaultAmountCents, DigiDollarGuideMath.DefaultTier,
            DigiDollarGuideMath.DefaultHealth, DigiDollarGuideMath.SamplePriceMicroUsd);
        var min = CollateralCalculator.RequiredSats(DigiDollarGuideMath.DefaultAmountCents, tier, DigiDollarGuideMath.DefaultHealth,
            DigiDollarGuideMath.SamplePriceMicroUsd);
        Assert.True(DigiDollarGuideMath.SamplePriceMicroUsd > 0);
        Assert.True(min > 0);
        Assert.Equal(min, ex.MinimumSats);
        Assert.Equal(CollateralCalculator.WithWalletMargin(min), ex.WalletSats);
        Assert.Equal(10_000, DigiDollarGuideMath.DefaultAmountCents);
        Assert.Equal(4, DigiDollarGuideMath.DefaultTier);
        Assert.Equal(150, DigiDollarGuideMath.DefaultHealth);
    }

    // 10
    [Fact]
    public void SampleQuote_CoversItself_AndReadsNoWallet()
    {
        var ex = DigiDollarGuideMath.Mint(10_000, 4, 150, DigiDollarGuideMath.SamplePriceMicroUsd);
        var q = DigiDollarGuideMath.ToSampleQuote(ex);
        Assert.True(q.FundsCover);
        Assert.Equal(0, q.AvailableSats);
        Assert.Equal(0, q.ShortfallSats);
        Assert.Equal(ex.WalletSats, q.CollateralSats);
        Assert.Equal(ex.TotalSats, q.TotalSats);
        Assert.Equal(ex.FeeSats, q.FeeSats);
        Assert.Equal(ex.MinimumSats, q.Source.MinimumSats);
        Assert.Equal(ex.FactorBps, q.Source.FactorBps);
        Assert.Equal(ex.EffectiveRatioPercent, q.Source.EffectiveRatio);
        Assert.Equal(ex.UnlockHeight, q.UnlockHeight);
    }

    [Theory]
    [InlineData(150)]
    [InlineData(80)]
    public void SampleRedeem_HasNoInputs(int health)
    {
        var mint = DigiDollarGuideMath.Mint(10_000, 4, 150, DigiDollarGuideMath.SamplePriceMicroUsd);
        var r = DigiDollarGuideMath.ToSampleRedeem(DigiDollarGuideMath.Redeem(10_000, health), mint);
        Assert.Empty(r.DdInputs);
        Assert.Empty(r.FeeInputs);
        Assert.Equal(r.RequiredBurnCents, r.BurnCents);
        Assert.Equal(mint.WalletSats, r.CollateralReturnSats);
        Assert.Equal(health < 100, r.Emergency);
        Assert.Equal(EmergencyBurnCalculator.RatioBps(health), r.ErrRatioBps);
        Assert.Equal(0, r.DdChangeCents);
        Assert.Equal(DigiDollarConsensus.MinDdTxFee, r.FeeSats);
    }
}
