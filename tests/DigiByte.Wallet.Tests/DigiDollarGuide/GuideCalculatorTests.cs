using DigiByte.Web.Services;
using Xunit;

namespace DigiByte.Wallet.Tests.DigiDollarGuide;

/// <summary>Spec 040 T031: the "How the numbers work" calculator's inputs (data-model "CalculatorInputs") and its figures.</summary>
public class GuideCalculatorTests
{
    [Fact]
    public void Defaults_AreTheWorkedExample()
    {
        var s = new GuideCalculatorState();
        Assert.Equal(10_000, s.AmountCents);
        Assert.Equal(4, s.Tier);
        Assert.Equal(DigiDollarGuideMath.SamplePriceMicroUsd, s.PriceMicroUsd);
        Assert.Equal(150, s.Health);
        Assert.Equal(CalculatorField.None, s.Changed);
    }

    [Theory]
    [InlineData(1, 10_000)]
    [InlineData(9_999, 10_000)]
    [InlineData(50_000, 50_000)]
    [InlineData(10_000_001, 10_000_000)]
    [InlineData(long.MaxValue, 10_000_000)]
    public void Amount_IsClamped(long cents, long expected)
    {
        var s = new GuideCalculatorState();
        s.SetAmount(cents);
        Assert.Equal(expected, s.AmountCents);
        Assert.Equal(CalculatorField.Amount, s.Changed);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(10)]
    [InlineData(-1)]
    public void Tier_AcceptsOnlyOneToNine(int tier)
    {
        var s = new GuideCalculatorState();
        s.SetTier(tier);
        Assert.Equal(4, s.Tier);
        s.SetTier(9);
        Assert.Equal(9, s.Tier);
        Assert.Equal(CalculatorField.Tier, s.Changed);
    }

    [Fact]
    public void PriceSteps_AreQuarterToFourTimesTheSample()
    {
        var p = DigiDollarGuideMath.SamplePriceMicroUsd;
        Assert.Equal(new[] { p / 4m, p / 2m, p, p * 2m, p * 4m }.Select(x => (long)Math.Round(x)), GuideCalculatorState.PriceSteps);
        var s = new GuideCalculatorState();
        s.PriceDown();
        s.PriceDown();
        s.PriceDown();
        Assert.Equal(GuideCalculatorState.PriceSteps[0], s.PriceMicroUsd);
        for (var i = 0; i < 9; i++) s.PriceUp();
        Assert.Equal(GuideCalculatorState.PriceSteps[^1], s.PriceMicroUsd);
        Assert.Equal(CalculatorField.Price, s.Changed);
    }

    [Fact]
    public void HealthSteps_CoverEveryBandEdge()
    {
        Assert.Equal([80, 85, 90, 95, 100, 110, 120, 150, 200], GuideCalculatorState.HealthSteps);
        var s = new GuideCalculatorState();
        s.SetHealth(115);
        Assert.Equal(150, s.Health);
        s.SetHealth(110);
        Assert.Equal(110, s.Health);
        s.HealthUp();
        Assert.Equal(120, s.Health);
        for (var i = 0; i < 20; i++) s.HealthDown();
        Assert.Equal(80, s.Health);
        Assert.Equal(CalculatorField.Health, s.Changed);
    }

    [Theory]
    [InlineData(100_000, 4, 110)]
    [InlineData(10_000, 1, 80)]
    [InlineData(10_000_000, 9, 200)]
    public void Example_IsTheGuideMath(long cents, int tier, int health)
    {
        var s = new GuideCalculatorState();
        s.SetAmount(cents);
        s.SetTier(tier);
        s.SetHealth(health);
        s.PriceUp();
        Assert.Equal(DigiDollarGuideMath.Mint(cents, tier, health, s.PriceMicroUsd), s.Example);
    }

    [Fact]
    public void AThousandDollarsForAYear_AtHealth115_HasTheOneAndAHalfFactor()
    {
        // Quickstart scenario 6: health 115% sits in the 110–119 band, ×1.5. The stepper offers the band's edge, 110.
        var ex = DigiDollarGuideMath.Mint(100_000, 4, 115, DigiDollarGuideMath.SamplePriceMicroUsd);
        Assert.Equal(15_000, ex.FactorBps);
        Assert.Equal(450, ex.EffectiveRatioPercent);
    }
}
