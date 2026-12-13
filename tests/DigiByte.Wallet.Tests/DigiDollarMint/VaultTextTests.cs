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

    /// <summary>Spec 041 FR-009: one table of looks, the single source for the badge and every explanation of it.</summary>
    [Fact]
    public void Looks_AreFourInAscendingOrderFromZero()
    {
        Assert.Equal(
            [
                new DdVaultLook(DdVaultTier.Bronze, 0),
                new DdVaultLook(DdVaultTier.Silver, 50_000),
                new DdVaultLook(DdVaultTier.Gold, 100_000),
                new DdVaultLook(DdVaultTier.Obsidian, 250_000),
            ],
            DdVaultText.Looks);
    }

    /// <summary>Spec 041 SC-005: the boundaries the explanations quote, and amounts below zero.</summary>
    [Theory]
    [InlineData(0, DdVaultTier.Bronze)]
    [InlineData(-1, DdVaultTier.Bronze)]
    [InlineData(long.MinValue, DdVaultTier.Bronze)]
    [InlineData(49_999, DdVaultTier.Bronze)]
    [InlineData(50_000, DdVaultTier.Silver)]
    [InlineData(99_999, DdVaultTier.Silver)]
    [InlineData(100_000, DdVaultTier.Gold)]
    [InlineData(249_999, DdVaultTier.Gold)]
    [InlineData(250_000, DdVaultTier.Obsidian)]
    public void Tier_ReadsTheLooksTable(long cents, DdVaultTier tier) => Assert.Equal(tier, DdVaultText.Tier(cents));

    [Fact]
    public void EveryLook_StartsAtItsOwnAmount()
    {
        foreach (var look in DdVaultText.Looks)
            Assert.Equal(look.Tier, DdVaultText.Tier(look.StartCents));
    }

    /// <summary>Spec 041: the amounts in the explanations are whole dollars, grouped the way the language groups them.</summary>
    [Theory]
    [InlineData(250_000, "$2,500")]
    [InlineData(100_000, "$1,000")]
    [InlineData(50_000, "$500")]
    [InlineData(0, "$0")]
    public void LookAmount_IsWholeDollars_InEnglish(long cents, string expected) =>
        Assert.Equal(expected, DdVaultText.LookAmount(cents, System.Globalization.CultureInfo.GetCultureInfo("en-US")));

    [Fact]
    public void LookAmount_UsesTheCulturesGrouping_InSpanish()
    {
        var es = System.Globalization.CultureInfo.GetCultureInfo("es-ES");
        Assert.Equal("$" + 2500m.ToString("N0", es), DdVaultText.LookAmount(250_000, es));
        Assert.Equal("$" + 100_000m.ToString("N0", es), DdVaultText.LookAmount(10_000_000, es));
    }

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

    // ─── Vault rows, the hub's DGB total and confirmations ───

    private static readonly DateTimeOffset Now = new(2026, 12, 8, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Row_OfAnOpenVault_SaysWhenItUnlocks()
    {
        var when = DdVaultText.RowWhen(Open(240), height: 760, Now);
        Assert.Equal(("dd.vault.row.unlocks", Now.AddHours(1)), when);
    }

    [Fact]
    public void Row_OfAReadyVault_SaysSinceWhen_CountedBackFromTheHeight()
    {
        var ready = Open(0) with { State = VaultState.Unlockable };
        Assert.Equal(("dd.vault.row.readySince", Now.AddMinutes(-60)), DdVaultText.RowWhen(ready, height: 1240, Now));
        Assert.Null(DdVaultText.RowWhen(ready, height: 0, Now)); // height not read yet: no made-up date
    }

    [Fact]
    public void Row_OfARedeemedVault_SaysWhenItWasRedeemed_AndExpiredSaysNothing()
    {
        var redeemed = Open(0) with { State = VaultState.Redeemed, RedeemHeight = 1100 };
        Assert.Equal(("dd.vault.row.redeemed", Now.AddMinutes(-35)), DdVaultText.RowWhen(redeemed, height: 1240, Now));
        Assert.Null(DdVaultText.RowWhen(Open(0) with { State = VaultState.Redeemed }, height: 1240, Now));
        Assert.Null(DdVaultText.RowWhen(Open(0) with { State = VaultState.Expired }, height: 1240, Now));
    }

    [Theory]
    [InlineData(173_142_857_000_000L, "1,731,429")]
    [InlineData(99_950_000_000L, "999.5")]
    [InlineData(100_000_000_000L, "1,000")]
    [InlineData(12_345_678L, "0.12")]
    public void DgbTotal_DropsTheCents_FromAThousandUp(long sats, string text) =>
        Assert.Equal(text, DdVaultText.DgbTotal(sats, System.Globalization.CultureInfo.GetCultureInfo("en-US")));

    [Theory]
    [InlineData(0, "history.confirmations.progress", 0)]
    [InlineData(1, "history.confirmations.progress", 1)]
    [InlineData(5, "history.confirmations.progress", 5)]
    [InlineData(6, "history.confirmed", null)]
    [InlineData(706, "history.confirmed", null)]
    public void Confirmations_CountToSix_ThenSayConfirmed(int confirmations, string key, int? count) =>
        Assert.Equal((key, count), DdConfirmations.For(confirmations));
}
