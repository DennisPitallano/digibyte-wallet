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
}
