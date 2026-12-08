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

    /// <summary>Under two days away an unlock says the time too (a 1-hour trial would otherwise just say today).</summary>
    [Fact]
    public void AnUnlockUnderTwoDaysAwayShowsTheTime()
    {
        var now = new DateTimeOffset(2026, 12, 8, 6, 0, 0, TimeSpan.Zero);
        var culture = System.Globalization.CultureInfo.InvariantCulture;

        Assert.Contains(":", DdVaultText.UnlockText(now.AddHours(1), now, culture));
        Assert.Contains(":", DdVaultText.UnlockText(now.AddHours(47), now, culture));
        Assert.DoesNotContain(":", DdVaultText.UnlockText(now.AddDays(30), now, culture));
    }

    [Fact]
    public void TimeLeftIsFifteenSecondsABlock() =>
        Assert.Equal(TimeSpan.FromMinutes(24), DdVaultText.TimeLeft(Open(96)));

    /// <summary>Each mint quick pick ($100, $500, $1,000, $2,500) gets its own metal; the trial vault is bronze.</summary>
    [Theory]
    [InlineData(10_000, DdVaultTier.Bronze)]
    [InlineData(49_999, DdVaultTier.Bronze)]
    [InlineData(50_000, DdVaultTier.Silver)]
    [InlineData(99_999, DdVaultTier.Silver)]
    [InlineData(100_000, DdVaultTier.Gold)]
    [InlineData(249_999, DdVaultTier.Gold)]
    [InlineData(250_000, DdVaultTier.Obsidian)]
    [InlineData(1_000_000, DdVaultTier.Obsidian)]      // $10,000
    [InlineData(10_000_000, DdVaultTier.Obsidian)]     // $100,000
    [InlineData(100_000_000, DdVaultTier.Obsidian)]    // $1,000,000
    public void TheMetalFollowsTheAmount(long cents, DdVaultTier tier) => Assert.Equal(tier, DdVaultText.Tier(cents));

    [Theory]
    [InlineData(DdVaultTier.Bronze, "tier-bronze")]
    [InlineData(DdVaultTier.Obsidian, "tier-obsidian")]
    public void EachMetalHasItsClass(DdVaultTier tier, string css) => Assert.Equal(css, DdVaultText.TierClass(tier));

    [Theory]
    [InlineData(VaultState.Pending, "pending")]
    [InlineData(VaultState.Open, "locked")]
    [InlineData(VaultState.Unlockable, "ready")]
    [InlineData(VaultState.RedeemPending, "redeeming")]
    [InlineData(VaultState.Redeemed, "redeemed")]
    [InlineData(VaultState.Expired, "expired")]
    public void EachStateHasItsOwnPill(VaultState state, string kind) =>
        Assert.Equal(kind, DdVaultText.StatusKind(Open(5_760) with { State = state }));

    /// <summary>"Unlocks in about …" on the mint done screen, for any lock: minutes and hours, then days, months, years.</summary>
    [Theory]
    [InlineData(0.5, "dd.time.min", 30)]
    [InlineData(-1, "dd.time.min", 1)]
    [InlineData(1, "dd.time.hours", 1)]
    [InlineData(35, "dd.time.hours", 35)]
    [InlineData(36, "dd.time.days", 2)]
    [InlineData(30 * 24, "dd.time.days", 30)]
    [InlineData(59 * 24, "dd.time.days", 59)]
    [InlineData(90 * 24, "dd.time.months", 3)]
    [InlineData(365 * 24, "dd.time.months", 12)]
    [InlineData(3 * 365.25 * 24, "dd.time.years", 3)]
    [InlineData(10 * 365.25 * 24, "dd.time.years", 10)]
    public void AboutSaysAnyWaitInItsUnit(double hours, string key, int count) =>
        Assert.Equal((key, count), DdVaultText.AboutKey(TimeSpan.FromHours(hours)));
}
