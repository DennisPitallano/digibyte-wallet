using System.Globalization;
using System.Text.RegularExpressions;

namespace DigiByte.Web.Services;

/// <summary>
/// What the Receive page takes from its address (spec 043). <c>amount</c> fills in the request panel as if typed;
/// <c>mint</c> + <c>tier</c> (or <c>trial=1</c>) say it came from the Mint notice, which shows the "from mint" line and
/// "Back to mint". The way back is built here from those numbers, never taken from the address, so it can't lead elsewhere.
/// </summary>
public static partial class ReceiveRoutes
{
    public const string Path = "/receive";

    /// <summary>The largest amount a request takes (the Receive page's request maximum).</summary>
    public const decimal MaxDgb = 21_000_000_000m;

    /// <summary>The DGB to ask for (null: none or not valid) and where "Back to mint" goes (null: not from the Mint screen).</summary>
    public sealed record Query(decimal? AmountDgb, string? MintTarget)
    {
        /// <summary>Both an amount and the mint it is for: only then does Receive say the amount is what the mint needs (FR-007).</summary>
        public bool FromMint => AmountDgb is not null && MintTarget is not null;
    }

    public static Query FromQuery(string? amount, string? mint, string? tier, string? trial)
    {
        string? target = DigiDollarMintRoutes.LockStepFromQuery(mint, tier) is { } lockStep
            ? DigiDollarMintRoutes.LockStep(lockStep.Cents, lockStep.Tier)
            : trial == "1" ? DigiDollarMintRoutes.TrialAmountStepPath : null;
        return new Query(AmountFrom(amount), target);
    }

    /// <summary>Plain digits with at most 8 decimals (invariant), above 0 and at most <see cref="MaxDgb"/>. Null otherwise.</summary>
    public static decimal? AmountFrom(string? value)
    {
        if (string.IsNullOrEmpty(value) || value.Length > 24 || !AmountPattern().IsMatch(value)) return null;
        if (!decimal.TryParse(value, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var dgb)) return null;
        return dgb is > 0 and <= MaxDgb ? dgb : null;
    }

    [GeneratedRegex(@"^[0-9]+(\.[0-9]{1,8})?$")]
    private static partial Regex AmountPattern();
}
