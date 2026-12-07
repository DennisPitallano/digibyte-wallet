using DigiByte.Crypto.DigiDollar.Models;
using NBitcoin;

namespace DigiByte.Crypto.DigiDollar;

/// <summary>
/// Core's collateral arithmetic (spec 015 US5, research R3; <c>src/digidollar/validation.cpp:920</c>,
/// <c>src/consensus/dca.cpp:163</c>, <c>src/digidollar/txbuilder.cpp:117</c> @ v9.26.7). Pure (FR-012).
/// </summary>
public static class CollateralCalculator
{
    private const long Coin = 100_000_000;
    private const int BpsScale = 10_000;

    /// <summary>The health (DCA) factor in bps: below 110 → 20000; 110–119 → 15000; 120–149 → 12500; 150 and up → 10000.</summary>
    public static int FactorBps(int health)
    {
        health = Math.Clamp(health, 0, 30_000);
        return health switch
        {
            <= 109 => 20_000,
            <= 119 => 15_000,
            <= 149 => 12_500,
            _ => 10_000,
        };
    }

    /// <summary>Core's <c>ApplyDCAForHealth</c>: <c>ceil(base × bps / 10000)</c>; 0 for health outside 0–30000.</summary>
    public static int EffectiveRatio(LockTier tier, int health)
    {
        ArgumentNullException.ThrowIfNull(tier);
        if (health is < 0 or > 30_000) return 0;
        var adjusted = (Int128)tier.RatioPercent * FactorBps(health);
        var ratio = (adjusted + BpsScale - 1) / BpsScale;
        return ratio > int.MaxValue ? int.MaxValue : (int)ratio;
    }

    /// <summary>
    /// Core's <c>CalculateRequiredCollateral</c>: <c>ceil(cents × COIN × effectiveRatio × 100 / priceMicroUsd)</c> in 128-bit
    /// arithmetic. Returns 0 (no valid amount) for non-positive inputs or a result above <c>MAX_MONEY</c>.
    /// </summary>
    public static long RequiredSats(long cents, LockTier tier, int health, long priceMicroUsd)
    {
        ArgumentNullException.ThrowIfNull(tier);
        if (cents <= 0 || priceMicroUsd <= 0) return 0;
        var ratio = EffectiveRatio(tier, health);
        if (ratio <= 0 || ratio == int.MaxValue) return 0;
        var numerator = (Int128)cents * Coin * ratio * 100;
        var result = (numerator + priceMicroUsd - 1) / priceMicroUsd;
        return result > DigiDollarConsensus.MaxMoney ? 0 : (long)result;
    }

    /// <summary>Core's <c>ApplyCollateralSafetyMargin</c>: <c>floor(x × 101 / 100)</c>; 0 for x ≤ 0 or above <c>MAX_MONEY</c>.</summary>
    public static long WithWalletMargin(long requiredSats)
    {
        if (requiredSats <= 0) return 0;
        var padded = (Int128)requiredSats * 101 / 100;
        return padded > DigiDollarConsensus.MaxMoney ? 0 : (long)padded;
    }

    /// <summary>
    /// Checks the node's estimate locally (FR-021): the factor matches the health band, the minimum equals
    /// <see cref="RequiredSats"/>, and the wallet figure equals <see cref="WithWalletMargin"/> of it. A restricted
    /// estimate or a failed check gives <see cref="NoQuote"/>.
    /// </summary>
    public static CollateralQuoteResult CheckQuote(CollateralEstimate? estimate)
    {
        if (estimate is null) return new NoQuote("unavailable");
        if (estimate.Restricted) return new NoQuote($"restricted:{estimate.Reason ?? "unknown"}");
        var tier = DigiDollarConsensus.TierByIndex(estimate.Tier);
        if (tier is null || estimate.PrincipalCents <= 0 || estimate.PriceMicroUsd <= 0 || estimate.Height <= 0)
            return new NoQuote("missing_field");
        if (estimate.FactorBps != FactorBps(estimate.Health) || estimate.EffectiveRatio != EffectiveRatio(tier, estimate.Health))
            return new NoQuote("factor_band_mismatch");
        var required = RequiredSats(estimate.PrincipalCents, tier, estimate.Health, estimate.PriceMicroUsd);
        if (required <= 0 || estimate.MinimumSats != required) return new NoQuote("minimum_mismatch");
        if (estimate.WalletSats != WithWalletMargin(required)) return new NoQuote("margin_mismatch");
        return new CollateralQuote(estimate.PrincipalCents, estimate.Tier, estimate.PriceMicroUsd, estimate.Health,
            estimate.FactorBps, estimate.EffectiveRatio, estimate.MinimumSats, estimate.WalletSats, estimate.Height);
    }
}

/// <summary>Core's emergency-redemption burn (spec 015, research R5; <c>src/consensus/err.cpp:76,100</c> @ v9.26.7).</summary>
public static class EmergencyBurnCalculator
{
    private const int NormalBps = 10_000;

    /// <summary>Health ≥ 100 → 10000; 95–99 → 9500; 90–94 → 9000; 85–89 → 8500; below 85 → 8000.</summary>
    public static int RatioBps(int health) => health switch
    {
        >= 100 => NormalBps,
        >= 95 => 9_500,
        >= 90 => 9_000,
        >= 85 => 8_500,
        _ => 8_000,
    };

    /// <summary>
    /// The DigiDollar that must be burned to redeem a vault of <paramref name="principalCents"/> at
    /// <paramref name="health"/>: the principal at 100% or more, else <c>ceil(p × 10000 / bps)</c>. At most 125% of p.
    /// </summary>
    public static long Required(long principalCents, int health)
    {
        if (principalCents <= 0) return 0;
        if (health >= 100) return principalCents;
        var bps = RatioBps(health);
        var required = ((Int128)principalCents * NormalBps + bps - 1) / bps;
        return required > long.MaxValue ? long.MaxValue : (long)required;
    }

    /// <summary>The 125% ceiling the burn never exceeds: <c>ceil(p × 10000 / 8000)</c>.</summary>
    public static long Cap(long principalCents) =>
        principalCents <= 0 ? 0 : (long)(((Int128)principalCents * NormalBps + 8_000 - 1) / 8_000);
}

/// <summary>
/// Core's DigiDollar fee estimate (spec 015, research R6; <c>txbuilder.cpp:151</c> and <c>EstimateTransactionVSize</c>).
/// There's no fee-rate parameter: Core always uses 35,000,000 sat/kB with a 0.1 DGB floor (FR-007b).
/// </summary>
public static class DigiDollarFeeEstimator
{
    private const int WitnessBytesPerInput = 110;

    /// <summary><c>vsize0 = floor((base×3 + base + 110×inputs)/4)</c>, then <c>+ floor(vsize0 × 35 / 100)</c>, with base the
    /// unsigned size.</summary>
    public static long EstimateVSize(Transaction unsigned)
    {
        ArgumentNullException.ThrowIfNull(unsigned);
        // Core measures the unsigned skeleton: no scriptSigs, no witness. Strip them so a signed copy gives the same answer.
        var skeleton = unsigned.Clone();
        foreach (var input in skeleton.Inputs)
        {
            input.ScriptSig = Script.Empty;
            input.WitScript = WitScript.Empty;
        }
        long baseSize = skeleton.GetSerializedSize();
        var total = baseSize + (long)WitnessBytesPerInput * unsigned.Inputs.Count;
        var vsize0 = (baseSize * 3 + total) / 4;
        return vsize0 + vsize0 * 35 / 100;
    }

    /// <summary>The calculated fee without the floor: <c>floor(vsize × rate / 1000)</c>, rate in sat/kB (default 35,000,000).</summary>
    public static long CalculatedFee(Transaction unsigned, long feeRatePerKb = DigiDollarConsensus.MinDdFeeRate) =>
        EstimateVSize(unsigned) * feeRatePerKb / 1000;

    /// <summary><c>max(floor(vsize × rate / 1000), 10,000,000)</c>, rate in sat/kB (default 35,000,000, Core's redeem rate).</summary>
    public static long Fee(Transaction unsigned, long feeRatePerKb = DigiDollarConsensus.MinDdFeeRate) =>
        Math.Max(CalculatedFee(unsigned, feeRatePerKb), DigiDollarConsensus.MinDdTxFee);

    /// <summary>
    /// A mint's fee as Core's Qt wallet sets it: <see cref="Fee"/> at <see cref="DigiDollarConsensus.QtMintFeeRate"/>. That
    /// is the 0.1 DGB floor for any mint under 20,000 vB (conflict C1 in the format record).
    /// </summary>
    public static long MintFee(Transaction unsigned) => Fee(unsigned, DigiDollarConsensus.QtMintFeeRate);
}
