using System.Globalization;

namespace DigiByte.Web.Services;

/// <summary>
/// Addresses into the Mint screen. The guide's demonstration hands the amount the person tried to the real Amount step
/// (spec 042 FR-013) as <c>?amount=</c>, in dollars; the Mint screen re-checks it, quotes it as if typed, and never skips a step.
/// </summary>
public static class DigiDollarMintRoutes
{
    public const string AmountStepPath = "/digidollar/mint?step=amount";

    /// <summary>The Amount step, with <paramref name="cents"/> filled in when given.</summary>
    public static string AmountStep(long? cents) => cents is long c
        ? AmountStepPath + "&amount=" + (c / 100m).ToString("0.##", CultureInfo.InvariantCulture)
        : AmountStepPath;

    /// <summary>
    /// The cents in an <c>amount</c> query value: plain digits with at most two decimals (invariant culture), from the
    /// smallest to the largest mint. Null for anything else, which the Mint screen then ignores.
    /// </summary>
    public static long? AmountFromQuery(string? value)
    {
        if (string.IsNullOrEmpty(value) || value.Length > 16) return null;
        if (!decimal.TryParse(value, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var dollars)) return null;
        var cents = dollars * 100m;
        if (cents != decimal.Truncate(cents)) return null;
        var c = (long)cents;
        return c is >= DigiDollarMintViewModel.MinCents and <= DigiDollarMintViewModel.MaxCents ? c : null;
    }

    /// <summary>
    /// The guide's amount to fill in on opening the Mint screen: only for a real mint, and only once the wallet is unlocked.
    /// Locked, the guard sends the person to unlock with this address (amount and all) and back, so it is read then.
    /// </summary>
    public static long? GuideAmountToFill(string? query, bool trial, bool unlocked) =>
        trial || !unlocked ? null : AmountFromQuery(query);

    /// <summary>Whether to take <c>amount=</c> out of the address once read, so Back or a reload doesn't fill it in again.</summary>
    public static bool DropAmountFromAddress(string? query, bool trial, bool unlocked) => query is not null && !trial && unlocked;

    public const string LockStepPath = "/digidollar/mint?step=lock";

    public const string TrialAmountStepPath = "/digidollar/mint?trial=1&step=amount";

    /// <summary>
    /// The Lock step at this amount and lock (spec 043 FR-007a, "Back to mint" from Receive): the Mint screen sets both, quotes
    /// afresh and drops them from the address.
    /// </summary>
    public static string LockStep(long cents, int tier) =>
        LockStepPath + "&amount=" + (cents / 100m).ToString("0.##", CultureInfo.InvariantCulture)
        + "&tier=" + tier.ToString(CultureInfo.InvariantCulture);

    /// <summary>The amount and lock in a Lock-step address: as <see cref="AmountFromQuery"/>, with a lock from 1 to 9. Null otherwise.</summary>
    public static (long Cents, int Tier)? LockStepFromQuery(string? amount, string? tier)
    {
        if (AmountFromQuery(amount) is not long cents) return null;
        if (tier is not { Length: 1 } || tier[0] is < '1' or > '9') return null;
        return (cents, tier[0] - '0');
    }

    /// <summary>
    /// "Receive DGB" from the Mint notice (spec 043 FR-006): Receive with the DGB to ask for, and the mint to come back to
    /// (its amount and lock, or the trial). Plain <c>/receive</c> with nothing to ask for, or more than a request can carry.
    /// </summary>
    public static string ReceiveFor(long dgbSats, long cents, int tier, bool trial)
    {
        var dgb = dgbSats / 100_000_000m;
        if (dgb <= 0 || dgb > ReceiveRoutes.MaxDgb) return ReceiveRoutes.Path;
        var amount = dgb.ToString("0.########", CultureInfo.InvariantCulture);
        return trial
            ? $"{ReceiveRoutes.Path}?amount={amount}&trial=1"
            : $"{ReceiveRoutes.Path}?amount={amount}&mint={(cents / 100m).ToString("0.##", CultureInfo.InvariantCulture)}&tier={tier.ToString(CultureInfo.InvariantCulture)}";
    }
}
