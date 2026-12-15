using System.Globalization;
using DigiByte.Crypto.DigiDollar;
using DigiByte.Web.Services;
using Xunit;

namespace DigiByte.Wallet.Tests.DigiDollarGuide;

/// <summary>Spec 042 FR-011, FR-012: the guide's mint demonstration at an amount the person types.</summary>
public class GuideDemoAmountTests
{
    private static DemoMintDisplay Sample(long cents = 10_000, int tier = 4) =>
        new(DigiDollarGuideMath.Mint(cents, tier, 150, DigiDollarGuideMath.SamplePriceMicroUsd), CultureInfo.InvariantCulture);

    [Fact]
    public void AtAmount_KeepsTheTier_AndRecomputes()
    {
        var d = Sample().AtAmount(250_000);
        var expected = DigiDollarGuideMath.Mint(250_000, 4, 150, DigiDollarGuideMath.SamplePriceMicroUsd);
        Assert.Equal(250_000, d.Example.AmountCents);
        Assert.Equal(4, d.Example.Tier);
        Assert.Equal(expected.WalletSats, d.Example.WalletSats);
        Assert.Equal(expected.WalletSats, d.Quote!.CollateralSats);
    }

    [Fact]
    public void AtTier_KeepsAnEnteredAmount()
    {
        var d = Sample().AtAmount(250_000).AtTier(9);
        Assert.Equal(250_000, d.Example.AmountCents);
        Assert.Equal(9, d.Example.Tier);
    }

    [Fact]
    public void TheDemo_NeverSaysMoreDgb()
    {
        var d = Sample().AtAmount(10_000_000);
        Assert.Null(d.AvailableSats);
        Assert.All(DigiDollarGuideMath.StandardTiers(), t => Assert.False(d.EstimateShort(t)));
    }

    [Theory]
    [InlineData("en-US")]
    [InlineData("es-ES")]
    public void TheFieldsText_ReadsBackInItsOwnLanguage(string name)
    {
        // T035: the text is rewritten in the new language when it changes, so the next keystroke reads it right.
        var c = CultureInfo.GetCultureInfo(name);
        foreach (var cents in new long[] { 10_000, 250_050, 1_234_567, 10_000_000 })
            Assert.Equal(cents, GuideAmountText.Read(GuideAmountText.Format(cents, c), c));
    }

    [Fact]
    public void EnglishText_IsMisreadInSpanish_WhichIsWhyItIsRewritten()
    {
        var es = CultureInfo.GetCultureInfo("es-ES");
        Assert.NotEqual(250_050, GuideAmountText.Read("2500.5", es));
        Assert.Equal("2500,5", GuideAmountText.Format(250_050, es));
    }

    [Theory]
    [InlineData("")]
    [InlineData("abc")]
    [InlineData("-5")]
    public void Nonsense_ReadsAsZero(string text) => Assert.Equal(0, GuideAmountText.Read(text, CultureInfo.InvariantCulture));
}
