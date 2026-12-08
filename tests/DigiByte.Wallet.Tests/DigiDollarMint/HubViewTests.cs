using DigiByte.Wallet.Models;
using DigiByte.Web.Services;
using Xunit;

namespace DigiByte.Wallet.Tests.DigiDollarMint;

/// <summary>Spec 016 polish: the hub's vault filters and metal totals, activity kinds and day groups, the countdown and the calendar file.</summary>
public class HubViewTests
{
    private static Vault V(VaultState state, long cents = 10_000, string txid = "a", string? redeem = null, string? pendingRedeem = null) => new()
    {
        MintTxid = txid,
        CollateralVout = 0,
        State = state,
        CollateralSats = 1,
        PrincipalCents = cents,
        Tier = 0,
        UnlockHeight = 1000,
        RedeemTxid = redeem,
        PendingRedeemTxid = pendingRedeem,
        OwnerKeyHex = "",
        OwnerIndex = 0,
        OwnerCoinType = 1,
    };

    private static DigiDollarTransaction Tx(string txid, DdDirection dir, DateTimeOffset at) =>
        new(txid, dir, null, 100, null, 1, at, DdTxStatus.Confirmed);

    [Fact]
    public void ARedeemThatBurnedMoreThanThePrincipal_IsAnEmergencyRedeem()
    {
        var at = DateTimeOffset.UtcNow;
        Vault[] vaults = [V(VaultState.Redeemed, 10_000, "m1", redeem: "r1"), V(VaultState.Redeemed, 10_000, "m2", redeem: "r2"),
            V(VaultState.RedeemPending, 10_000, "m3", pendingRedeem: "r3")];
        DigiDollarTransaction Burn(string txid, long cents) => Tx(txid, DdDirection.Sent, at) with { AmountCents = cents };

        Assert.True(DdHubView.IsEmergencyRedeem(Burn("r1", 10_527), vaults));
        Assert.False(DdHubView.IsEmergencyRedeem(Burn("r2", 10_000), vaults));
        Assert.True(DdHubView.IsEmergencyRedeem(Burn("R3", 12_500), vaults)); // pending, any case
        Assert.False(DdHubView.IsEmergencyRedeem(Burn("other", 99_999), vaults));
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(3.9, 0)]
    [InlineData(4, 1)]
    [InlineData(24.9, 1)]
    [InlineData(25, 2)]
    [InlineData(600, 2)]
    public void ALongWait_SaysWhatItIsWaitingFor_ThenThatTheNetworkIsSlow(double seconds, int stage) =>
        Assert.Equal(stage, DdHubView.LoadStage(TimeSpan.FromSeconds(seconds)));

    [Theory]
    [InlineData(VaultState.Pending, DdVaultFilter.Locked)]
    [InlineData(VaultState.Open, DdVaultFilter.Locked)]
    [InlineData(VaultState.Unlockable, DdVaultFilter.Ready)]
    [InlineData(VaultState.RedeemPending, DdVaultFilter.Ready)]
    [InlineData(VaultState.Redeemed, DdVaultFilter.Redeemed)]
    public void EachVaultSitsUnderOneChipAndAll(VaultState state, DdVaultFilter chip)
    {
        var v = V(state);
        Assert.True(DdHubView.Matches(v, DdVaultFilter.All));
        foreach (var f in new[] { DdVaultFilter.Locked, DdVaultFilter.Ready, DdVaultFilter.Redeemed })
            Assert.Equal(f == chip, DdHubView.Matches(v, f));
    }

    [Fact]
    public void AnExpiredAttemptIsNeverListed()
    {
        var v = V(VaultState.Expired);
        Assert.All(Enum.GetValues<DdVaultFilter>(), f => Assert.False(DdHubView.Matches(v, f)));
    }

    [Fact]
    public void MetalTotalsCountOnlyVaultsStillHoldingDgb_BronzeFirst()
    {
        var totals = DdHubView.MetalTotals([
            V(VaultState.Open, 300_000),
            V(VaultState.Open, 10_000),
            V(VaultState.Unlockable, 20_000),
            V(VaultState.Redeemed, 10_000),
            V(VaultState.Expired, 10_000),
        ]);
        Assert.Equal([new DdMetalTotal(DdVaultTier.Bronze, 2, 30_000), new DdMetalTotal(DdVaultTier.Obsidian, 1, 300_000)], totals);
    }

    [Fact]
    public void MintsAndRedeemsAreKnownByTheirVault()
    {
        var vaults = new[] { V(VaultState.Redeemed, txid: "m1", redeem: "r1"), V(VaultState.RedeemPending, txid: "m2", pendingRedeem: "r2") };
        var at = DateTimeOffset.UnixEpoch;
        Assert.Equal(DdActivityKind.Mint, DdHubView.Kind(Tx("M1", DdDirection.Received, at), vaults));
        Assert.Equal(DdActivityKind.Redeem, DdHubView.Kind(Tx("r1", DdDirection.Sent, at), vaults));
        Assert.Equal(DdActivityKind.Redeem, DdHubView.Kind(Tx("r2", DdDirection.Sent, at), vaults));
        Assert.Equal(DdActivityKind.Received, DdHubView.Kind(Tx("x", DdDirection.Received, at), vaults));
        Assert.Equal(DdActivityKind.Sent, DdHubView.Kind(Tx("x", DdDirection.Sent, at), vaults));
        Assert.Equal(DdActivityKind.Self, DdHubView.Kind(Tx("x", DdDirection.SelfTransfer, at), vaults));
    }

    [Theory]
    [InlineData(DdActivityKind.Received, DdActivityFilter.Received)]
    [InlineData(DdActivityKind.Sent, DdActivityFilter.Sent)]
    [InlineData(DdActivityKind.Mint, DdActivityFilter.Vaults)]
    [InlineData(DdActivityKind.Redeem, DdActivityFilter.Vaults)]
    public void ActivityChips(DdActivityKind kind, DdActivityFilter chip)
    {
        Assert.True(DdHubView.Matches(kind, DdActivityFilter.All));
        foreach (var f in new[] { DdActivityFilter.Received, DdActivityFilter.Sent, DdActivityFilter.Vaults })
            Assert.Equal(f == chip, DdHubView.Matches(kind, f));
    }

    [Fact]
    public void ActivityGroupsByLocalDay_NewestFirst()
    {
        var zone = TimeZoneInfo.CreateCustomTimeZone("plus8", TimeSpan.FromHours(8), "plus8", "plus8");
        var groups = DdHubView.ByDay([
            Tx("a", DdDirection.Sent, new DateTimeOffset(2026, 12, 7, 10, 0, 0, TimeSpan.Zero)),  // 18:00 on the 7th locally
            Tx("b", DdDirection.Sent, new DateTimeOffset(2026, 12, 7, 17, 0, 0, TimeSpan.Zero)),  // 01:00 on the 8th locally
            Tx("c", DdDirection.Sent, new DateTimeOffset(2026, 12, 7, 2, 0, 0, TimeSpan.Zero)),   // 10:00 on the 7th locally
        ], zone);
        Assert.Equal([new DateOnly(2026, 12, 8), new DateOnly(2026, 12, 7)], groups.Select(g => g.Day));
        Assert.Equal(["a", "c"], groups[1].Items.Select(t => t.Txid));
    }

    [Fact]
    public void TodayAndYesterdayHaveWords()
    {
        var today = new DateOnly(2026, 12, 8);
        Assert.Equal("dd.history.today", DdHubView.DayKey(today, today));
        Assert.Equal("dd.history.yesterday", DdHubView.DayKey(today.AddDays(-1), today));
        Assert.Null(DdHubView.DayKey(today.AddDays(-2), today));
    }

    [Theory]
    [InlineData(30 * 1440, "dd.vault.countdown.dh", 30, 0)]
    [InlineData(29 * 1440 + 23 * 60 + 59, "dd.vault.countdown.dh", 29, 23)]
    [InlineData(1440, "dd.vault.countdown.dh", 1, 0)]
    [InlineData(1439, "dd.vault.countdown.hm", 23, 59)]
    [InlineData(60, "dd.vault.countdown.hm", 1, 0)]
    [InlineData(59, "dd.vault.countdown.m", 59, 0)]
    [InlineData(1, "dd.vault.countdown.m", 1, 0)]
    [InlineData(0, "dd.vault.countdown.soon", 0, 0)]
    [InlineData(-5, "dd.vault.countdown.soon", 0, 0)]
    public void CountdownRoundsDown(int minutes, string key, int a, int b) =>
        Assert.Equal((key, a, b), DdHubView.Countdown(TimeSpan.FromMinutes(minutes) + TimeSpan.FromSeconds(30)));

    [Fact]
    public void CalendarFileIsAValidEventWithNothingOnChainInIt()
    {
        var at = new DateTimeOffset(2027, 1, 6, 9, 30, 0, TimeSpan.FromHours(-5));
        var ics = DdHubView.Ics(at, DateTimeOffset.UnixEpoch, "Vault unlocks", "Open the wallet; redeem it, then\nenjoy", "abc");
        Assert.StartsWith("BEGIN:VCALENDAR\r\nVERSION:2.0\r\n", ics);
        Assert.EndsWith("END:VEVENT\r\nEND:VCALENDAR\r\n", ics);
        Assert.Contains("DTSTART:20270106T143000Z\r\n", ics);
        Assert.Contains("DTEND:20270106T150000Z\r\n", ics);
        Assert.Contains("DESCRIPTION:Open the wallet\\; redeem it\\, then\\nenjoy\r\n", ics);
        Assert.DoesNotContain("\n\n", ics.Replace("\r\n", "|"));
        Assert.Equal(ics.Split("\r\n").Length - 1, ics.Count(c => c == '\n'));
        Assert.Contains("UID:abc@digibyte-wallet\r\n", ics);
    }

    /// <summary>Re-adding a vault to the calendar updates its event; the ID is not the txid and changes with the device's salt.</summary>
    [Fact]
    public void CalendarIdIsStablePerVaultAndHidesTheTxid()
    {
        var txid = new string('a', 64);
        var id = DdHubView.CalendarUid("salt", txid, 0);
        Assert.Equal(id, DdHubView.CalendarUid("salt", txid, 0));
        Assert.NotEqual(id, DdHubView.CalendarUid("salt", txid, 1));
        Assert.NotEqual(id, DdHubView.CalendarUid("other", txid, 0));
        Assert.Equal(32, id.Length);
        Assert.DoesNotContain("aaaaaaaa", id);
    }

    [Theory]
    [InlineData(0, "0:00")]
    [InlineData(23.9, "0:23")]
    [InlineData(245, "4:05")]
    [InlineData(3729, "1:02:09")]
    [InlineData(-5, "0:00")]
    public void TheSealingClockReadsMinutesAndSeconds(double seconds, string expected) =>
        Assert.Equal(expected, DdHubView.Elapsed(TimeSpan.FromSeconds(seconds)));

    /// <summary>An open hub re-reads the vault list on a new block only when some vault can change on it.</summary>
    [Fact]
    public void ANewBlockRereadsVaultsOnlyWhenOneCanChange()
    {
        var locked = V(VaultState.Open) with { UnlockHeight = 1000 };
        Assert.False(DdHubView.VaultsDueForRefresh([locked], 999, 990));        // not unlocked yet
        Assert.True(DdHubView.VaultsDueForRefresh([locked], 1000, 990));        // unlock height reached
        Assert.False(DdHubView.VaultsDueForRefresh([locked], 1000, 1000));      // already read at this tip
        Assert.True(DdHubView.VaultsDueForRefresh([V(VaultState.Pending)], 5, 4));        // confirming
        Assert.True(DdHubView.VaultsDueForRefresh([V(VaultState.RedeemPending)], 5, 4));  // being redeemed
        Assert.False(DdHubView.VaultsDueForRefresh([V(VaultState.Unlockable), V(VaultState.Redeemed)], 5, 4));
        Assert.False(DdHubView.VaultsDueForRefresh([V(VaultState.Pending)], 0, 0)); // no tip known
        // A failed read is tried again on the next block, even with every vault simply locked (FR-018).
        Assert.True(DdHubView.VaultsDueForRefresh([locked], 999, 990, stale: true));
        Assert.True(DdHubView.VaultsDueForRefresh([], 5, 4, stale: true));
        Assert.False(DdHubView.VaultsDueForRefresh([locked], 990, 990, stale: true)); // the tip hasn't moved: the node is still down
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(1, false)] // one read may be from before the redeem went out
    [InlineData(2, true)]
    public void ARedeemIsTakenAsDroppedOnTheSecondReadyRead(int reads, bool dropped) =>
        Assert.Equal(dropped, DdHubView.RedeemDropped(reads));

    /// <summary>"Redeem the next one": another ready vault the DigiDollar left covers, soonest unlocked first.</summary>
    [Fact]
    public void TheNextVaultToRedeemIsOneTheDigiDollarLeftCovers()
    {
        var current = V(VaultState.RedeemPending, 10_000, "cur");
        var big = V(VaultState.Unlockable, 50_000, "big") with { UnlockHeight = 900 };
        var small = V(VaultState.Unlockable, 10_000, "small") with { UnlockHeight = 950 };
        var later = V(VaultState.Unlockable, 10_000, "later") with { UnlockHeight = 990 };
        Vault[] all = [current, big, small, later, V(VaultState.Open, 10_000, "locked")];

        Assert.Equal("big", DdHubView.NextToRedeem(all, current.Key, 60_000)!.MintTxid);   // covers the oldest
        Assert.Equal("small", DdHubView.NextToRedeem(all, current.Key, 20_000)!.MintTxid); // only the $100s fit
        Assert.Null(DdHubView.NextToRedeem(all, current.Key, 9_999));
        Assert.Null(DdHubView.NextToRedeem([V(VaultState.Unlockable, 10_000, "cur")], new VaultKey("cur", 0), 99_999)); // not itself
    }

    /// <summary>No "Redeem the next one" because the DigiDollar left is short: the done screen says how much more the cheapest needs.</summary>
    [Fact]
    public void WhenNoReadyVaultIsCovered_TheShortfallIsTheCheapestOnesGap()
    {
        var current = V(VaultState.RedeemPending, 10_000, "cur");
        Vault[] all = [current, V(VaultState.Unlockable, 50_000, "big"), V(VaultState.Unlockable, 10_000, "small"), V(VaultState.Open, 1_000, "locked")];

        Assert.Equal(2_500, DdHubView.NextShortCents(all, current.Key, 7_500));
        Assert.Equal(10_000, DdHubView.NextShortCents(all, current.Key, -500)); // a negative "left" counts as none
        Assert.Null(DdHubView.NextShortCents(all, current.Key, 10_000));         // the $100 one is covered
        Assert.Null(DdHubView.NextShortCents([current], current.Key, 0));          // no other vault is ready
    }
}
