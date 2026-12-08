using System.Globalization;
using System.Text;
using DigiByte.Wallet.Models;

namespace DigiByte.Web.Services;

/// <summary>The Vaults tab's filter chips.</summary>
public enum DdVaultFilter { All, Locked, Ready, Redeemed }

/// <summary>The Activity tab's filter chips.</summary>
public enum DdActivityFilter { All, Received, Sent, Vaults }

/// <summary>What an activity row was: a payment in or out, a move between own addresses, or a vault mint or redeem.</summary>
public enum DdActivityKind { Received, Sent, Self, Mint, Redeem }

/// <summary>Vaults of one metal still holding DGB: how many and the DigiDollar they minted.</summary>
public sealed record DdMetalTotal(DdVaultTier Tier, int Count, long Cents);

/// <summary>Activity rows of one local day, newest first.</summary>
public sealed record DdDayGroup(DateOnly Day, IReadOnlyList<DigiDollarTransaction> Items);

/// <summary>
/// Pure logic behind the hub's lists (spec 016 polish): vault filters and metal totals, activity kinds, filters and day groups,
/// the vault page's countdown and its calendar file. No rendering, so it is unit-tested.
/// </summary>
public static class DdHubView
{
    /// <summary>Locked: confirming or time-locked. Ready: can be redeemed, or is being redeemed. All: every vault (expired attempts never are).</summary>
    public static bool Matches(Vault v, DdVaultFilter filter) => filter switch
    {
        DdVaultFilter.Locked => v.State is VaultState.Pending or VaultState.Open,
        DdVaultFilter.Ready => v.State is VaultState.Unlockable or VaultState.RedeemPending,
        DdVaultFilter.Redeemed => v.State is VaultState.Redeemed,
        _ => v.State is not VaultState.Expired,
    };

    public static int Count(IEnumerable<Vault> vaults, DdVaultFilter filter) => vaults.Count(v => Matches(v, filter));

    /// <summary>Per metal, bronze to obsidian, the vaults still holding DGB (not redeemed, not expired). Metals with none are left out.</summary>
    public static IReadOnlyList<DdMetalTotal> MetalTotals(IEnumerable<Vault> vaults) => vaults
        .Where(v => v.State is VaultState.Pending or VaultState.Open or VaultState.Unlockable or VaultState.RedeemPending)
        .GroupBy(v => DdVaultText.Tier(v.PrincipalCents))
        .OrderBy(g => g.Key)
        .Select(g => new DdMetalTotal(g.Key, g.Count(), g.Sum(v => v.PrincipalCents)))
        .ToList();

    /// <summary>A transaction that minted or redeemed one of the wallet's vaults is that, whatever its DigiDollar direction.</summary>
    public static DdActivityKind Kind(DigiDollarTransaction tx, IEnumerable<Vault> vaults)
    {
        foreach (var v in vaults)
        {
            if (string.Equals(v.MintTxid, tx.Txid, StringComparison.OrdinalIgnoreCase)) return DdActivityKind.Mint;
            if (string.Equals(v.RedeemTxid, tx.Txid, StringComparison.OrdinalIgnoreCase)
                || string.Equals(v.PendingRedeemTxid, tx.Txid, StringComparison.OrdinalIgnoreCase)) return DdActivityKind.Redeem;
        }
        return tx.Direction switch
        {
            DdDirection.Received => DdActivityKind.Received,
            DdDirection.Sent => DdActivityKind.Sent,
            _ => DdActivityKind.Self,
        };
    }

    /// <summary>
    /// A redeem that burned more DigiDollar than its vault minted: an emergency redeem, taken while network health was under 100%.
    /// A normal redeem burns exactly the principal.
    /// </summary>
    public static bool IsEmergencyRedeem(DigiDollarTransaction tx, IEnumerable<Vault> vaults) =>
        vaults.FirstOrDefault(v => string.Equals(v.RedeemTxid, tx.Txid, StringComparison.OrdinalIgnoreCase)
                                   || string.Equals(v.PendingRedeemTxid, tx.Txid, StringComparison.OrdinalIgnoreCase)) is { } vault
        && tx.AmountCents > vault.PrincipalCents;

    /// <summary>A running wait as "0:23", "4:05", or "1:02:09" from an hour; never negative.</summary>
    public static string Elapsed(TimeSpan t)
    {
        var s = (long)Math.Max(0, Math.Floor(t.TotalSeconds));
        return s >= 3600 ? $"{s / 3600}:{s / 60 % 60:00}:{s % 60:00}" : $"{s / 60}:{s % 60:00}";
    }

    /// <summary>After this long a loading screen says what it is waiting for.</summary>
    public static readonly TimeSpan SlowAfter = TimeSpan.FromSeconds(4);

    /// <summary>After this long it says the network is slow, and offers a way back.</summary>
    public static readonly TimeSpan VerySlowAfter = TimeSpan.FromSeconds(25);

    /// <summary>0: placeholders only; 1: "checking with the network"; 2: "the network is slow", with a way back.</summary>
    public static int LoadStage(TimeSpan waited) => waited < SlowAfter ? 0 : waited < VerySlowAfter ? 1 : 2;

    /// <summary>Moves between own addresses show only under All.</summary>
    public static bool Matches(DdActivityKind kind, DdActivityFilter filter) => filter switch
    {
        DdActivityFilter.Received => kind == DdActivityKind.Received,
        DdActivityFilter.Sent => kind == DdActivityKind.Sent,
        DdActivityFilter.Vaults => kind is DdActivityKind.Mint or DdActivityKind.Redeem,
        _ => true,
    };

    /// <summary>Rows grouped by the day they happened in <paramref name="zone"/>, newest day and newest row first.</summary>
    public static IReadOnlyList<DdDayGroup> ByDay(IEnumerable<DigiDollarTransaction> items, TimeZoneInfo zone) => items
        .OrderByDescending(t => t.Timestamp)
        .GroupBy(t => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(t.Timestamp, zone).DateTime))
        .Select(g => new DdDayGroup(g.Key, g.ToList()))
        .ToList();

    /// <summary>"dd.history.today", "dd.history.yesterday", or null for an older day (shown as a date).</summary>
    public static string? DayKey(DateOnly day, DateOnly today) =>
        day == today ? "dd.history.today" : day == today.AddDays(-1) ? "dd.history.yesterday" : null;

    /// <summary>
    /// The countdown's words, as a key and its two numbers: "29 d 23 h" a day or more out, "5 h 12 m" within a day, "12 m" within an
    /// hour, "under a minute" after that. Rounded down, so it never promises more than is left.
    /// </summary>
    public static (string Key, int A, int B) Countdown(TimeSpan left)
    {
        if (left < TimeSpan.Zero) left = TimeSpan.Zero;
        if (left.TotalDays >= 1) return ("dd.vault.countdown.dh", (int)left.TotalDays, left.Hours);
        if (left.TotalHours >= 1) return ("dd.vault.countdown.hm", left.Hours, left.Minutes);
        if (left.TotalMinutes >= 1) return ("dd.vault.countdown.m", left.Minutes, 0);
        return ("dd.vault.countdown.soon", 0, 0);
    }

    /// <summary>
    /// A calendar event ID for one vault: the same each time (re-adding updates the event), and an HMAC under a random value kept
    /// on the device, so the ID says nothing about the vault on chain.
    /// </summary>
    public static string CalendarUid(string deviceSalt, string mintTxid, int vout)
    {
        using var h = new System.Security.Cryptography.HMACSHA256(Encoding.UTF8.GetBytes(deviceSalt));
        return Convert.ToHexString(h.ComputeHash(Encoding.UTF8.GetBytes($"{mintTxid}:{vout}")))[..32].ToLowerInvariant();
    }

    /// <summary>
    /// An iCalendar event at the estimated unlock time, with a reminder when it starts. Nothing in it names the vault on chain (no
    /// txid, no amount, no address), since calendars sync to other services; a fresh UID each time.
    /// </summary>
    public static string Ics(DateTimeOffset unlockAt, DateTimeOffset now, string summary, string description, string uid)
    {
        static string Utc(DateTimeOffset t) => t.UtcDateTime.ToString("yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture);
        static string Esc(string s) => s.Replace("\\", "\\\\").Replace(";", "\\;").Replace(",", "\\,").Replace("\r\n", "\\n").Replace("\n", "\\n");
        var b = new StringBuilder();
        void Line(string s) => b.Append(s).Append("\r\n");
        Line("BEGIN:VCALENDAR");
        Line("VERSION:2.0");
        Line("PRODID:-//DigiByte Wallet//DigiDollar//EN");
        Line("CALSCALE:GREGORIAN");
        Line("BEGIN:VEVENT");
        Line($"UID:{uid}@digibyte-wallet");
        Line($"DTSTAMP:{Utc(now)}");
        Line($"DTSTART:{Utc(unlockAt)}");
        Line($"DTEND:{Utc(unlockAt.AddMinutes(30))}");
        Line($"SUMMARY:{Esc(summary)}");
        Line($"DESCRIPTION:{Esc(description)}");
        Line("BEGIN:VALARM");
        Line("ACTION:DISPLAY");
        Line("TRIGGER:PT0M");
        Line($"DESCRIPTION:{Esc(summary)}");
        Line("END:VALARM");
        Line("END:VEVENT");
        Line("END:VCALENDAR");
        return b.ToString();
    }

    /// <summary>
    /// Whether a new tip is worth re-reading the vault list for while the hub stays open: some vault can change state on a block
    /// (confirming, being redeemed, or locked with its unlock height reached), or the last read failed (<paramref name="stale"/>):
    /// a new tip means the node answers again, so the list stops saying it is out of date without reopening (FR-018). False
    /// when the tip hasn't moved since the last read.
    /// </summary>
    public static bool VaultsDueForRefresh(IEnumerable<Vault> vaults, int tip, int lastReadAt, bool stale = false) =>
        tip > 0 && tip > lastReadAt && (stale || vaults.Any(v => v.State is VaultState.Pending or VaultState.RedeemPending
            || v.State == VaultState.Open && v.UnlockHeight <= tip));

    /// <summary>
    /// A redeem watched while the vault opens didn't go through: the vault list has said "ready to redeem" on
    /// <paramref name="readyReadsInARow"/> reads in a row. Two, so a list read from before the redeem went out isn't taken for a failure.
    /// </summary>
    public static bool RedeemDropped(int readyReadsInARow) => readyReadsInARow >= 2;

    /// <summary>
    /// When no other ready vault is covered by the DigiDollar left: how much more DigiDollar the cheapest one needs. Null when one is
    /// covered, or no other vault is ready.
    /// </summary>
    public static long? NextShortCents(IEnumerable<Vault> vaults, VaultKey current, long ddLeftCents)
    {
        var others = vaults.Where(v => v.State == VaultState.Unlockable && v.Key != current).ToList();
        if (others.Count == 0 || others.Any(v => v.PrincipalCents <= ddLeftCents)) return null;
        return others.Min(v => v.PrincipalCents) - Math.Max(0, ddLeftCents);
    }

    /// <summary>
    /// The vault "Redeem the next one" offers: another vault ready to redeem, soonest unlocked first, whose amount the DigiDollar
    /// left covers. An emergency redeem can need more than the amount; its review says so.
    /// </summary>
    public static Vault? NextToRedeem(IEnumerable<Vault> vaults, VaultKey current, long ddLeftCents) =>
        vaults.Where(v => v.State == VaultState.Unlockable && v.Key != current && v.PrincipalCents <= ddLeftCents)
            .OrderBy(v => v.UnlockHeight).FirstOrDefault();
}
