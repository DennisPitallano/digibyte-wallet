using DigiByte.Wallet.Models;
using DigiByte.Web.Layout;
using DigiByte.Web.Services;

namespace DigiByte.Wallet.Tests.DigiDollarMint;

/// <summary>
/// What the DigiDollar menu carries (spec 039): the scanned recipient handed to DigiDollar Send, in memory and once,
/// and the number of vaults ready to redeem shown on Vaults (FR-017).
/// </summary>
public class DdMenuTests
{
    [Fact]
    public void The_handoff_gives_the_address_once()
    {
        var handoff = new DdRecipientHandoff();
        handoff.Set("dd-address");

        Assert.Equal("dd-address", handoff.Take());
        Assert.Null(handoff.Take());
    }

    [Fact]
    public void A_newer_scan_replaces_the_one_waiting()
    {
        var handoff = new DdRecipientHandoff();
        handoff.Set("first");
        handoff.Set("second");

        Assert.Equal("second", handoff.Take());
    }

    [Fact]
    public void An_empty_handoff_gives_nothing()
    {
        Assert.Null(new DdRecipientHandoff().Take());
    }

    private static Vault V(VaultState state, int vout = 0) => new()
    {
        MintTxid = new string('a', 64), CollateralVout = vout, State = state, CollateralSats = 1, PrincipalCents = 10_000,
        Tier = 1, UnlockHeight = 2000, OwnerKeyHex = new string('c', 64), OwnerIndex = 0, OwnerCoinType = 1,
    };

    private static VaultList List(IReadOnlyList<Vault> own, IReadOnlyList<Vault>? core = null) =>
        new(own, false, null, null, 1000) { CoreVaults = core ?? [] };

    [Fact]
    public void Only_vaults_ready_to_redeem_are_counted()
    {
        var list = List([
            V(VaultState.Unlockable, 0), V(VaultState.Unlockable, 1),
            V(VaultState.Pending, 2), V(VaultState.Open, 3), V(VaultState.RedeemPending, 4),
            V(VaultState.Redeemed, 5), V(VaultState.Expired, 6),
        ]);

        Assert.Equal(2, DdMenuCount.Ready(list));
    }

    [Fact]
    public void Vaults_watched_in_DigiByte_Core_are_not_counted()
    {
        // They cannot be redeemed here, so the hub's "ready to redeem" pill leaves them out too.
        Assert.Equal(0, DdMenuCount.Ready(List([], core: [V(VaultState.Unlockable)])));
    }

    [Fact]
    public void An_empty_list_counts_nothing()
    {
        Assert.Equal(0, DdMenuCount.Ready(VaultList.Empty));
    }

    // ----- Which place is lit (spec 039, FR-006 as revised): a screen under a place lights that place -----

    [Theory]
    [InlineData(DdSection.Overview, null, true, DdPlace.Overview)]
    [InlineData(DdSection.Activity, null, true, DdPlace.Activity)]
    [InlineData(DdSection.Vaults, null, true, DdPlace.Vaults)]
    [InlineData(DdSection.Receive, "overview", false, DdPlace.Receive)]
    public void A_place_s_own_screen_lights_it(DdSection section, string? from, bool showVaults, DdPlace expected)
    {
        Assert.Equal(expected, DdMenuPlaces.Current(section, from, showVaults));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("overview")]
    [InlineData("something-else")]
    public void Send_and_Mint_light_Overview_where_they_are_opened(string? from)
    {
        Assert.Equal(DdPlace.Overview, DdMenuPlaces.Current(DdSection.None, from, showVaults: true));
    }

    [Fact]
    public void A_screen_opened_from_Activity_lights_Activity()
    {
        Assert.Equal(DdPlace.Activity, DdMenuPlaces.Current(DdSection.None, "activity", true));
        Assert.Equal(DdPlace.Activity, DdMenuPlaces.Current(DdSection.Receive, "activity", true));
    }

    [Fact]
    public void A_screen_opened_from_Vaults_lights_Vaults_while_it_is_in_the_menu()
    {
        Assert.Equal(DdPlace.Vaults, DdMenuPlaces.Current(DdSection.Receive, "vaults", showVaults: true));
        Assert.Equal(DdPlace.Overview, DdMenuPlaces.Current(DdSection.None, "vaults", showVaults: false));
    }

    [Fact]
    public void Receive_lights_Overview_while_Vaults_holds_position_4()
    {
        Assert.Equal(DdPlace.Overview, DdMenuPlaces.Current(DdSection.Receive, "overview", showVaults: true));
    }

    [Fact]
    public void The_Vaults_page_lights_Overview_when_Vaults_is_not_in_the_menu()
    {
        // The hub shows Overview there.
        Assert.Equal(DdPlace.Overview, DdMenuPlaces.Current(DdSection.Vaults, null, showVaults: false));
    }

    // ----- "Current page" or only "current" (aria-current="page" / "true") -----

    [Theory]
    [InlineData(DdSection.Overview, 1, true)]
    [InlineData(DdSection.Activity, 2, true)]
    [InlineData(DdSection.Vaults, 2, true)]
    public void A_place_s_own_screen_is_the_current_page(DdSection section, int depth, bool showVaults)
    {
        Assert.True(DdMenuPlaces.IsOwnScreen(section, depth, showVaults));
    }

    [Theory]
    [InlineData(DdSection.None, 2, true)]       // Send, Mint
    [InlineData(DdSection.Vaults, 4, true)]     // a vault's page
    [InlineData(DdSection.Vaults, 5, true)]     // its redeem
    [InlineData(DdSection.Receive, 2, true)]    // Receive while Vaults holds position 4
    [InlineData(DdSection.Vaults, 2, false)]    // the Vaults list while Overview is lit
    public void A_screen_under_a_place_is_not_its_page(DdSection section, int depth, bool showVaults)
    {
        Assert.False(DdMenuPlaces.IsOwnScreen(section, depth, showVaults));
    }

    [Fact]
    public void Receive_is_its_own_page_while_it_holds_position_4()
    {
        Assert.True(DdMenuPlaces.IsOwnScreen(DdSection.Receive, 2, showVaults: false));
    }
}
