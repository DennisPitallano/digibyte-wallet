using DigiByte.Web.Services;
using Xunit;

namespace DigiByte.Wallet.Tests;

/// <summary>Spec 043 FR-005, FR-007, FR-007a: what Receive takes from its address.</summary>
public class ReceiveAmountQueryTests
{
    [Theory]
    [InlineData("1275000", "1275000")]
    [InlineData("0.5", "0.5")]
    [InlineData("1.12345678", "1.12345678")]
    [InlineData("21000000000", "21000000000")]
    public void AValidAmount_IsTaken(string value, string expected) =>
        Assert.Equal(decimal.Parse(expected, System.Globalization.CultureInfo.InvariantCulture), ReceiveRoutes.FromQuery(value, null, null, null).AmountDgb);

    [Theory]
    [InlineData("0")]
    [InlineData("-1")]
    [InlineData("1.123456789")]
    [InlineData("21000000001")]
    [InlineData("abc")]
    [InlineData("1,5")]
    [InlineData("1e5")]
    [InlineData(" 5")]
    [InlineData("1234567890123456789012345")]
    [InlineData("")]
    [InlineData(null)]
    public void AnythingElse_IsIgnored(string? value) => Assert.Null(ReceiveRoutes.FromQuery(value, null, null, null).AmountDgb);

    [Fact]
    public void FromARealMint_BackGoesToItsLockStep()
    {
        var q = ReceiveRoutes.FromQuery("1275000", "2500", "3", null);
        Assert.Equal("/digidollar/mint?step=lock&amount=2500&tier=3", q.MintTarget);
        Assert.True(q.FromMint);
    }

    [Fact]
    public void FromTheTrial_BackGoesToTheTrialsAmountStep()
    {
        var q = ReceiveRoutes.FromQuery("42", null, null, "1");
        Assert.Equal("/digidollar/mint?trial=1&step=amount", q.MintTarget);
        Assert.True(q.FromMint);
    }

    [Theory]
    [InlineData("50", "3", null)]
    [InlineData("2500", "12", null)]
    [InlineData(null, null, "yes")]
    [InlineData("https://evil.example", "3", null)]
    public void BadMintDetails_GiveNoWayBack(string? mint, string? tier, string? trial)
    {
        var q = ReceiveRoutes.FromQuery("500", mint, tier, trial);
        Assert.Equal(500m, q.AmountDgb);
        Assert.Null(q.MintTarget);
        Assert.False(q.FromMint); // an amount alone only fills in the panel: no "from mint" line
    }

    [Fact]
    public void AnInvalidAmount_WithValidMintDetails_KeepsTheWayBack()
    {
        var q = ReceiveRoutes.FromQuery("0", "2500", "3", null);
        Assert.Null(q.AmountDgb);
        Assert.NotNull(q.MintTarget);
        Assert.False(q.FromMint);
    }

    [Fact]
    public void NoQuery_IsReceiveAsToday()
    {
        var q = ReceiveRoutes.FromQuery(null, null, null, null);
        Assert.Null(q.AmountDgb);
        Assert.Null(q.MintTarget);
    }
}
