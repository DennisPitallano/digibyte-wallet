using DigiByte.Web.Services;
using Xunit;

namespace DigiByte.Wallet.Tests.DigiDollarMint;

/// <summary>Spec 042 FR-013: the amount the guide's demonstration hands to the real Amount step (<c>?amount=</c>).</summary>
public class MintAmountQueryTests
{
    [Theory]
    [InlineData("100", 10_000)]
    [InlineData("2500", 250_000)]
    [InlineData("2500.5", 250_050)]
    [InlineData("100000", 10_000_000)]
    public void InRange_IsCents(string value, long cents) => Assert.Equal(cents, DigiDollarMintRoutes.AmountFromQuery(value));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("99.99")]
    [InlineData("100000.01")]
    [InlineData("abc")]
    [InlineData("-5")]
    [InlineData("1e3")]
    [InlineData("2,500")]
    [InlineData("2500.555")]
    [InlineData(" 2500")]
    public void Anything_Else_IsIgnored(string? value) => Assert.Null(DigiDollarMintRoutes.AmountFromQuery(value));

    [Fact]
    public void AmountStep_CarriesWholeDollarsOnlyWhenGiven()
    {
        Assert.Equal("/digidollar/mint?step=amount", DigiDollarMintRoutes.AmountStep(null));
        Assert.Equal("/digidollar/mint?step=amount&amount=2500", DigiDollarMintRoutes.AmountStep(250_000));
        Assert.Equal("/digidollar/mint?step=amount&amount=2500.5", DigiDollarMintRoutes.AmountStep(250_050));
    }

    [Theory]
    // query, trial, unlocked → cents to fill, drop it from the address
    [InlineData("2500", false, true, 250_000L, true)]
    [InlineData("2500", false, false, null, false)] // locked: the guard takes the address (amount and all) through unlock
    [InlineData("2500", true, true, null, false)]   // the trial's amount is fixed
    [InlineData("abc", false, true, null, true)]    // ignored, but not left in the address
    [InlineData(null, false, true, null, false)]
    public void TheGuidesAmount_IsTakenOnlyOnceUnlocked(string? query, bool trial, bool unlocked, long? fill, bool drop)
    {
        Assert.Equal(fill, DigiDollarMintRoutes.GuideAmountToFill(query, trial, unlocked));
        Assert.Equal(drop, DigiDollarMintRoutes.DropAmountFromAddress(query, trial, unlocked));
    }
}
