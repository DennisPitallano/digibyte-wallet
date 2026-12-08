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

    /// <summary>Receive opened from a redeem short of DigiDollar returns to that redeem; anything else falls back to the tab.</summary>
    [Fact]
    public void ReceiveReturnsToTheRedeemItCameFrom()
    {
        var redeem = DdHubRoutes.Redeem(new string('a', 64), 1, "vaults");

        Assert.Equal($"/digidollar/vaults/{new string('a', 64)}/1/redeem?from=vaults", redeem);
        Assert.Equal(redeem, DdHubRoutes.ReceiveBack(redeem, "vaults"));
    }

    [Theory]
    [InlineData("https://elsewhere.example/digidollar/vaults")]
    [InlineData("//elsewhere.example")]
    [InlineData("/digidollar/send")]
    [InlineData("/digidollar/vaults/abc/0/redeem?from=vaults")]
    [InlineData("/digidollar/vaults/aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa/0/redeem?from=vaults\n")]
    [InlineData(null)]
    public void ReceiveIgnoresABackThatIsNotARedeemOfThisWallet(string? back) =>
        Assert.Equal("/digidollar/vaults", DdHubRoutes.ReceiveBack(back, "vaults"));

    /// <summary>The hub's "ready to redeem" pill: one ready vault opens its redeem, several open Vaults on the Ready chip.</summary>
    [Fact]
    public void TheReadyPillGoesToTheRedeemWhenOneVaultIsReady()
    {
        var one = Ready('c');
        Assert.Equal(DdHubRoutes.Redeem(one.MintTxid, 0, "overview"), DdHubRoutes.Ready([one]));
        Assert.Equal("/digidollar/vaults?filter=ready", DdHubRoutes.Ready([one, Ready('d')]));
        Assert.Equal("/digidollar/vaults", DdHubRoutes.Ready([]));
    }

    [Theory]
    [InlineData("ready", DdVaultFilter.Ready)]
    [InlineData("READY", DdVaultFilter.Ready)]
    [InlineData("locked", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void OnlyTheReadyFilterIsTakenFromTheAddress(string? query, DdVaultFilter? expected) =>
        Assert.Equal(expected, DdHubRoutes.FilterFrom(query));

    private static DigiByte.Wallet.Models.Vault Ready(char id) => new()
    {
        MintTxid = new string(id, 64),
        CollateralVout = 0,
        State = DigiByte.Wallet.Models.VaultState.Unlockable,
        CollateralSats = 1,
        PrincipalCents = 10_000,
        Tier = 0,
        UnlockHeight = 1000,
        BlocksToUnlock = 0,
        OwnerKeyHex = "",
        OwnerIndex = 0,
        OwnerCoinType = 1,
    };

    [Fact]
    public void ARedeemLinkKeepsOnlyAKnownTab() =>
        Assert.EndsWith("?from=vaults", DdHubRoutes.Redeem(new string('a', 64), 0, "https://x"));

    [Theory]
    [InlineData("activity", "activity")]
    [InlineData("overview", "overview")]
    [InlineData(null, "vaults")]
    [InlineData("", "vaults")]
    [InlineData("vaults&step=opening", "vaults")]
    public void TheVaultPageKeepsOnlyAKnownTab(string? from, string tab) =>
        Assert.Equal($"/digidollar/vaults/{new string('b', 64)}/2?from={tab}", DdHubRoutes.VaultPage(new string('b', 64), 2, from));

    /// <summary>After the slide the address says the vault is opening, so a reload shows that and not the review.</summary>
    [Fact]
    public void TheOpeningAddressIsTheRedeemPlusTheStep() =>
        Assert.Equal(DdHubRoutes.Redeem(new string('a', 64), 1, "activity") + "&step=opening",
            DdHubRoutes.RedeemOpening(new string('a', 64), 1, "activity"));

    [Fact]
    public void AnOddTxidIsEscapedInTheLink() =>
        Assert.StartsWith("/digidollar/vaults/a%3Fb%2Fc/0?", DdHubRoutes.VaultPage("a?b/c", 0, "vaults"));

    [Fact]
    public void TheHubTabsShareOnePageKey()
    {
        // The hub's tabs are one page with three routes and no route values.
        var none = new Dictionary<string, object?>();
        Assert.Equal(DdHubRoutes.PageKey(typeof(DigiByte.Web.Pages.DigiDollar), none), DdHubRoutes.PageKey(typeof(DigiByte.Web.Pages.DigiDollar), none));
        Assert.NotEqual(DdHubRoutes.PageKey(typeof(DigiByte.Web.Pages.DigiDollar), none), DdHubRoutes.PageKey(typeof(DigiByte.Web.Pages.DigiDollarMint), none));
    }

    [Fact]
    public void AnotherVaultIsAnotherPage()
    {
        var a = new Dictionary<string, object?> { ["Txid"] = new string('a', 64), ["Vout"] = 0 };
        var b = new Dictionary<string, object?> { ["Txid"] = new string('b', 64), ["Vout"] = 0 };
        var page = typeof(DigiByte.Web.Pages.DigiDollarVault);
        Assert.NotEqual(DdHubRoutes.PageKey(page, a), DdHubRoutes.PageKey(page, b));
        Assert.Equal(DdHubRoutes.PageKey(page, a), DdHubRoutes.PageKey(page, new Dictionary<string, object?> { ["Vout"] = 0, ["Txid"] = new string('a', 64) }));
    }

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
