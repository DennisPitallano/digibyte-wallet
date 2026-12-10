using DigiByte.Wallet.Models;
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
}
