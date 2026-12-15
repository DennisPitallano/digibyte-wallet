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
}
