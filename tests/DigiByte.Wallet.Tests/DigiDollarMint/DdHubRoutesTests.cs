using DigiByte.Web.Services;
using Xunit;

namespace DigiByte.Wallet.Tests.DigiDollarMint;

/// <summary>Spec 016 US7: screens below the hub return to the tab they came from, and the tabs share one page.</summary>
public class DdHubRoutesTests
{
    [Theory]
    [InlineData("vaults", "/digidollar/vaults")]
    [InlineData("activity", "/digidollar/activity")]
    [InlineData("overview", "/digidollar")]
    [InlineData(null, "/digidollar")]
    [InlineData("https://elsewhere.example", "/digidollar")]
    public void BackGoesToTheReferringTab(string? from, string expected) =>
        Assert.Equal(expected, DdHubRoutes.BackTo(from));

    [Theory]
    [InlineData("/digidollar")]
    [InlineData("/digidollar/vaults")]
    [InlineData("/digidollar/activity/")]
    public void TheHubTabsShareOnePageKey(string path) =>
        Assert.Equal("/digidollar", DdHubRoutes.PageKey(path));

    [Theory]
    [InlineData("/digidollar/send")]
    [InlineData("/digidollar/receive")]
    [InlineData("/")]
    public void OtherPathsKeepTheirOwnKey(string path) =>
        Assert.Equal(path, DdHubRoutes.PageKey(path));
}
