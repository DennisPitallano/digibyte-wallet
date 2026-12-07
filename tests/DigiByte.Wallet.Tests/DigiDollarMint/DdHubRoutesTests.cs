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

    private static readonly string[] AllTabs = ["overview", "vaults", "activity"];

    [Theory]
    [InlineData("overview", "ArrowRight", "vaults")]
    [InlineData("vaults", "ArrowRight", "activity")]
    [InlineData("activity", "ArrowRight", "overview")] // wraps
    [InlineData("overview", "ArrowLeft", "activity")]  // wraps
    [InlineData("activity", "Home", "overview")]
    [InlineData("overview", "End", "activity")]
    public void ArrowsHomeAndEndMoveBetweenTabs(string current, string key, string expected) =>
        Assert.Equal(expected, DdHubRoutes.TabAfterKey(AllTabs, current, key));

    [Theory]
    [InlineData("overview", "Home")] // already there
    [InlineData("activity", "End")]
    [InlineData("vaults", "Enter")]  // not a moving key
    [InlineData("vaults", "ArrowDown")]
    public void KeysThatDontMoveReturnNull(string current, string key) =>
        Assert.Null(DdHubRoutes.TabAfterKey(AllTabs, current, key));

    [Fact]
    public void WithoutAVaultsTabRightGoesStraightToActivity() =>
        Assert.Equal("activity", DdHubRoutes.TabAfterKey(["overview", "activity"], "overview", "ArrowRight"));
}
