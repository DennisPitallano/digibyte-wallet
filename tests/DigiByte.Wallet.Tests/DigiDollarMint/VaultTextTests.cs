using DigiByte.Wallet.Models;
using DigiByte.Web.Services;
using Xunit;

namespace DigiByte.Wallet.Tests.DigiDollarMint;

/// <summary>Spec 016 US9: how many days a vault says it has left.</summary>
public class VaultTextTests
{
    private static Vault Open(int blocksToUnlock) => new()
    {
        MintTxid = new string('a', 64),
        CollateralVout = 0,
        State = VaultState.Open,
        CollateralSats = 1,
        PrincipalCents = 10_000,
        Tier = 0,
        UnlockHeight = 1000,
        BlocksToUnlock = blocksToUnlock,
        OwnerKeyHex = "",
        OwnerIndex = 0,
        OwnerCoinType = 1,
    };

    [Theory]
    [InlineData(0, 0)]
    [InlineData(94, 0)]        // a trial vault 24 minutes from opening unlocks today, not "in 1 day"
    [InlineData(5_759, 0)]     // just under a day
    [InlineData(5_760, 1)]     // one day at 15 seconds a block
    [InlineData(5_761, 2)]
    [InlineData(172_800, 30)]  // a fresh 30-day vault
    public void DaysLeftRoundsUpButSaysTodayWithinADay(int blocks, int days) =>
        Assert.Equal(days, DdVaultText.DaysLeft(Open(blocks)));
}
