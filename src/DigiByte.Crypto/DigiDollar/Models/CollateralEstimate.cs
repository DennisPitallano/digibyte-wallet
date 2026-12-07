namespace DigiByte.Crypto.DigiDollar.Models;

/// <summary>The node's <c>estimatecollateral</c> answer, as parsed (data-model.md "CollateralEstimate").</summary>
public sealed record CollateralEstimate(
    long PrincipalCents,
    int Tier,
    long PriceMicroUsd,
    int Health,
    int FactorBps,
    int EffectiveRatio,
    long MinimumSats,
    long WalletSats,
    bool Restricted,
    string? Reason,
    int Height);

/// <summary>
/// The result of <see cref="CollateralCalculator.CheckQuote"/>: a <see cref="CollateralQuote"/> the wallet may build from,
/// or <see cref="NoQuote"/> with the reason.
/// </summary>
public abstract record CollateralQuoteResult
{
    private protected CollateralQuoteResult() { }
}

/// <summary>A checked quote. Usable for building until <see cref="UsableUntilHeight"/> (quote height + 4, FR-022b).</summary>
public sealed record CollateralQuote(
    long PrincipalCents,
    int Tier,
    long PriceMicroUsd,
    int Health,
    int FactorBps,
    int EffectiveRatio,
    long MinimumSats,
    long WalletSats,
    int Height) : CollateralQuoteResult
{
    /// <summary>How many blocks after its height a quote may still be built from.</summary>
    public const int MaxAgeBlocks = 4;

    public int UsableUntilHeight => Height + MaxAgeBlocks;
}

/// <summary>No usable quote: <c>restricted:&lt;reason&gt;</c>, <c>factor_band_mismatch</c>, <c>minimum_mismatch</c>,
/// <c>margin_mismatch</c>, <c>missing_field</c> or <c>unavailable</c>.</summary>
public sealed record NoQuote(string Reason) : CollateralQuoteResult;
