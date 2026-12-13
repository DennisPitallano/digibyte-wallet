using System.Globalization;
using DigiByte.Wallet.Models;
using DigiByte.Wallet.Services;
using DigiByte.Wallet.Services.DigiDollarMint;

namespace DigiByte.Web.Services;

/// <summary>A vault's metal, by the DigiDollar it holds. Decoration: the tier is always written as words too.</summary>
public enum DdVaultTier { Bronze, Silver, Gold, Obsidian }

/// <summary>One vault look and the amount, in cents, from which it is drawn (spec 041). Display only: it changes nothing about the vault.</summary>
public sealed record DdVaultLook(DdVaultTier Tier, long StartCents);

/// <summary>The words for a vault (spec 016 US9): its state, the door's label, days left. State is always given in text.</summary>
public static class DdVaultText
{
    /// <summary>Whole days until unlock at 15 seconds a block, rounded up; 0 when it opens within a day ("unlocks today").</summary>
    public static int DaysLeft(Vault v)
    {
        var days = Math.Max(0, v.BlocksToUnlock) * 15.0 / 86_400;
        return days < 1 ? 0 : (int)Math.Ceiling(days);
    }

    public static DateTimeOffset UnlockDate(Vault v, DateTimeOffset now) => now.AddSeconds(Math.Max(0, v.BlocksToUnlock) * 15.0);

    /// <summary>Time until unlock at 15 seconds a block.</summary>
    public static TimeSpan TimeLeft(Vault v) => TimeSpan.FromSeconds(Math.Max(0, v.BlocksToUnlock) * 15.0);

    /// <summary>A wait under a day in words: "40 min" (at least 1), else whole hours, "3 h". Longer waits are said in days.</summary>
    public static string Soon(LocalizationService l, TimeSpan left)
    {
        var minutes = (int)Math.Ceiling(left.TotalMinutes);
        return minutes < 60 ? l.T("dd.time.min", Math.Max(1, minutes)) : l.T("dd.time.hours", (int)Math.Round(minutes / 60.0, MidpointRounding.AwayFromZero));
    }

    /// <summary>
    /// Any wait in words, for "Unlocks in about …": under 36 hours as <see cref="Soon"/>, then days (under 60), months (under two
    /// years), years. Each is rounded, so the count is always 2 or more past the first hours.
    /// </summary>
    public static string About(LocalizationService l, TimeSpan left)
    {
        var (key, count) = AboutKey(left);
        return l.T(key, count);
    }

    public static (string Key, int Count) AboutKey(TimeSpan left)
    {
        if (left < TimeSpan.Zero) left = TimeSpan.Zero;
        if (left < TimeSpan.FromHours(36))
        {
            var minutes = (int)Math.Ceiling(left.TotalMinutes);
            return minutes < 60 ? ("dd.time.min", Math.Max(1, minutes)) : ("dd.time.hours", (int)Math.Round(minutes / 60.0, MidpointRounding.AwayFromZero));
        }
        var days = (int)Math.Round(left.TotalDays, MidpointRounding.AwayFromZero);
        if (days < 60) return ("dd.time.days", days);
        var months = (int)Math.Round(left.TotalDays / 30.44, MidpointRounding.AwayFromZero);
        if (months < 24) return ("dd.time.months", months);
        return ("dd.time.years", (int)Math.Round(left.TotalDays / 365.25, MidpointRounding.AwayFromZero));
    }

    /// <summary>
    /// The date a vault row gives, at 15 seconds a block: when it unlocks (pending or open), when it became ready (unlockable),
    /// or when it was redeemed. Null when the row has nothing to date (an expired attempt, or a height not read yet).
    /// </summary>
    public static (string Key, DateTimeOffset At)? RowWhen(Vault v, int height, DateTimeOffset now) => v.State switch
    {
        VaultState.Pending or VaultState.Open => ("dd.vault.row.unlocks", UnlockDate(v, now)),
        VaultState.Unlockable when height > 0 => ("dd.vault.row.readySince", now.AddSeconds(-Math.Max(0, height - v.UnlockHeight) * 15.0)),
        VaultState.Redeemed when height > 0 && v.RedeemHeight is { } at => ("dd.vault.row.redeemed", now.AddSeconds(-Math.Max(0, height - at) * 15.0)),
        _ => null,
    };

    /// <summary>A DGB total for a half-width tile: whole DGB from 1,000 up (the cents add nothing there), else up to two places.</summary>
    public static string DgbTotal(long sats, CultureInfo culture)
    {
        var dgb = sats / 100_000_000m;
        return dgb >= 1000 ? Math.Round(dgb, MidpointRounding.AwayFromZero).ToString("#,##0", culture) : dgb.ToString("#,##0.##", culture);
    }

    /// <summary>An unlock estimate in local time: the date alone, or the date and time when it is under two days away
    /// (a 1-hour trial vault would otherwise just say today).</summary>
    public static string UnlockText(DateTimeOffset when, DateTimeOffset now, CultureInfo culture) =>
        when.ToLocalTime().ToString(when - now < TimeSpan.FromDays(2) ? "g" : "d", culture);

    /// <summary>When a vault was minted, in local time: the date, with the time when under two days ago.</summary>
    public static string MintedText(DateTimeOffset at, DateTimeOffset now, CultureInfo culture) =>
        at.ToLocalTime().ToString(now - at < TimeSpan.FromDays(2) ? "g" : "d", culture);

    /// <summary>A short date for a row or a nameplate: "Dec 8" ("8 de dic." in Spanish) this year, the short date before.</summary>
    public static string MintedShort(DateTimeOffset at, DateTimeOffset now, CultureInfo culture)
    {
        var local = at.ToLocalTime();
        if (local.Year != now.ToLocalTime().Year) return local.ToString("d", culture);
        // The culture's month-day order with the abbreviated month ("MMMM d" → "MMM d").
        var md = culture.DateTimeFormat.MonthDayPattern.Replace("MMMM", "MMM");
        return local.ToString(md, culture);
    }

    /// <summary>A DGB price to the micro-dollar: "$0.002438".</summary>
    public static string Price(long microUsd, CultureInfo culture) => "$" + (microUsd / 1_000_000m).ToString("#,##0.00####", culture);

    /// <summary>"+7.1%", "−14%" or "±0%" (under half a percent); empty without an end price.</summary>
    public static string ChangePercent(VaultWorth w, CultureInfo culture)
    {
        if (w.ChangePercent is not decimal p) return "";
        if (w.Direction == 0) return "±0%";
        var a = Math.Abs(p);
        return (p > 0 ? "+" : "−") + a.ToString(a < 10 ? "0.0" : "0", culture) + "%";
    }

    /// <summary>"+$212.40 (+14%)", "−$72.14 (−7.1%)" or "No change"; empty without an end price.</summary>
    public static string Change(LocalizationService l, VaultWorth w, CultureInfo culture)
    {
        if (w.ChangeCents is not long cents) return "";
        if (w.Direction == 0) return l.T("dd.vault.worth.noChange");
        return (cents >= 0 ? "+" : "−") + DigiDollarFormat.Usd(Math.Abs(cents), culture) + " (" + ChangePercent(w, culture) + ")";
    }

    /// <summary>The colour class of a change: green up, red down, none flat or unknown.</summary>
    public static string ChangeClass(VaultWorth? w) => w?.Direction switch { > 0 => "is-gain", < 0 => "is-loss", _ => "" };

    public static string State(LocalizationService l, Vault v) => v.State switch
    {
        VaultState.Pending => l.T("dd.vault.state.pending"),
        VaultState.Open => DaysLeft(v) switch
        {
            0 => l.T("dd.vault.state.openIn", Soon(l, TimeLeft(v))),
            1 => l.T("dd.vault.state.openDay"),
            var d => l.T("dd.vault.state.openDays", d),
        },
        // A Core vault is redeemed in Core, not here: its pill says where.
        VaultState.Unlockable => l.T(v.WatchOnly ? "dd.core.state.ready" : "dd.vault.state.ready"),
        VaultState.RedeemPending => l.T("dd.vault.state.redeeming"),
        VaultState.Redeemed => l.T("dd.vault.state.redeemed"),
        _ => l.T("dd.vault.state.expired"),
    };

    /// <summary>The state's look for DdVaultStatus: pending, locked, ready, redeeming, redeemed or expired.</summary>
    public static string StatusKind(Vault v) => v.State switch
    {
        VaultState.Pending => "pending",
        VaultState.Open => "locked",
        VaultState.Unlockable => "ready",
        VaultState.RedeemPending => "redeeming",
        VaultState.Redeemed => "redeemed",
        _ => "expired",
    };

    /// <summary>"Vault, $1,000, unlocks in 137 days".</summary>
    public static string Door(LocalizationService l, Vault v, Func<long, string> usd) =>
        l.T("dd.vault.door", usd(v.PrincipalCents), State(l, v));

    public static string ExpiredReason(LocalizationService l, Vault v) => v.ExpiredReason switch
    {
        MintExpiredReason.DoubleSpent => l.T("dd.vault.failed.doubleSpent"),
        _ => l.T("dd.vault.failed.window"),
    };

    /// <summary>
    /// The vault looks in ascending order of the amount each starts at: under $500 bronze (the $100 trial), $500 silver,
    /// $1,000 gold, $2,500 and up obsidian, one per mint quick pick. The single source for the badge and for every
    /// explanation of it: the Mint note's sheet, the guide and Help (spec 041 FR-009).
    /// </summary>
    public static IReadOnlyList<DdVaultLook> Looks { get; } =
    [
        new(DdVaultTier.Bronze, 0),
        new(DdVaultTier.Silver, 50_000),
        new(DdVaultTier.Gold, 100_000),
        new(DdVaultTier.Obsidian, 250_000),
    ];

    /// <summary>The look for an amount: the last one in <see cref="Looks"/> that starts at or below it (below zero counts as zero).</summary>
    public static DdVaultTier Tier(long principalCents)
    {
        var cents = Math.Max(0, principalCents);
        var tier = Looks[0].Tier;
        foreach (var look in Looks)
            if (look.StartCents <= cents) tier = look.Tier;
        return tier;
    }

    /// <summary>A look's starting amount in whole dollars, grouped as <paramref name="culture"/> groups numbers: "$2,500".</summary>
    public static string LookAmount(long cents, CultureInfo culture) => "$" + (cents / 100m).ToString("N0", culture);

    public static string TierClass(DdVaultTier tier) => "tier-" + tier.ToString().ToLowerInvariant();

    /// <summary>"Gold vault".</summary>
    public static string TierName(LocalizationService l, DdVaultTier tier) => l.T(tier switch
    {
        DdVaultTier.Silver => "dd.vault.tier.silver",
        DdVaultTier.Gold => "dd.vault.tier.gold",
        DdVaultTier.Obsidian => "dd.vault.tier.obsidian",
        _ => "dd.vault.tier.bronze",
    });

    /// <summary>"Gold", for the metal totals.</summary>
    public static string MetalName(LocalizationService l, DdVaultTier tier) => l.T(tier switch
    {
        DdVaultTier.Silver => "dd.vault.metal.silver",
        DdVaultTier.Gold => "dd.vault.metal.gold",
        DdVaultTier.Obsidian => "dd.vault.metal.obsidian",
        _ => "dd.vault.metal.bronze",
    });

    /// <summary>"30 days left", "1 day left", "About 40 min left".</summary>
    public static string Left(LocalizationService l, Vault v) => DaysLeft(v) switch
    {
        0 => l.T("dd.vault.left.soon", Soon(l, TimeLeft(v))),
        1 => l.T("dd.vault.left.day"),
        var d => l.T("dd.vault.left.days", d),
    };
}
