using DigiByte.Crypto.DigiDollar;
using DigiByte.Crypto.DigiDollar.Models;
using DigiByte.Wallet.Models;
using DigiByte.Wallet.Services;

namespace DigiByte.Web.Services;

/// <summary>
/// One mint worked out line by line, as the DigiDollar guide shows it (spec 040 data-model "MintWorkedExample"). Every figure comes
/// from Core's own arithmetic in <see cref="CollateralCalculator"/> and <see cref="DigiDollarConsensus"/>. When an input is out of
/// range, <see cref="IsValid"/> is false, <see cref="InvalidReason"/> says which, and every figure is 0.
/// </summary>
public sealed record MintWorkedExample(
    long AmountCents,
    int Tier,
    int LockBlocks,
    int RatioPercent,
    int Health,
    int FactorBps,
    int EffectiveRatioPercent,
    long PriceMicroUsd,
    long MinimumSats,
    long WalletSats,
    long FeeSats,
    long TotalSats,
    int UnlockHeight,
    int LockDays,
    int BufferBlocks,
    string? InvalidReason = null)
{
    public bool IsValid => InvalidReason is null;
}

/// <summary>One redeem worked out: the DigiDollar to burn at a given network health (spec 040 data-model "RedeemWorkedExample").</summary>
public sealed record RedeemWorkedExample(
    long PrincipalCents,
    int Health,
    bool Emergency,
    int RatioBps,
    long RequiredBurnCents,
    long ExtraCents,
    long CapCents,
    long FeeSats);

/// <summary>
/// The DigiDollar guide's numbers (spec 040 contracts/guide-math.md). Pure: no I/O, no clock, no services. It composes the consensus
/// code and copies none of its arithmetic, so the guide cannot teach a figure the real mint or redeem would not produce.
/// </summary>
public static class DigiDollarGuideMath
{
    /// <summary>
    /// The one sample DGB price used throughout the guide (FR-016a): the oracle price at release, to 2 significant figures
    /// (research R8). Changing it changes every example, and the tests still hold, because each figure is recomputed.
    /// </summary>
    public const long SamplePriceMicroUsd = 2_300;

    /// <summary>A plausible mainnet height for the unlock-height examples.</summary>
    public const int SampleTipHeight = 23_000_000;

    public const int DefaultHealth = 150;
    public const long DefaultAmountCents = 10_000;
    public const int DefaultTier = 4;
    public const double SecondsPerBlock = 15;

    public const long MinCents = 10_000;
    public const long MaxCents = 10_000_000;

    public static MintWorkedExample Mint(long amountCents, int tier, int health, long priceMicroUsd)
    {
        var reason = amountCents is < MinCents or > MaxCents ? "amount_range"
            : DigiDollarConsensus.TierByIndex(tier) is null ? "tier"
            : health is < 0 or > 30_000 ? "health"
            : priceMicroUsd <= 0 ? "price"
            : null;
        if (reason is not null)
            return new MintWorkedExample(amountCents, tier, 0, 0, health, 0, 0, priceMicroUsd, 0, 0, 0, 0, 0, 0, 0, reason);

        var t = DigiDollarConsensus.TierByIndex(tier)!;
        var minimum = CollateralCalculator.RequiredSats(amountCents, t, health, priceMicroUsd);
        if (minimum <= 0)
            return new MintWorkedExample(amountCents, tier, 0, 0, health, 0, 0, priceMicroUsd, 0, 0, 0, 0, 0, 0, 0, "price");
        var wallet = CollateralCalculator.WithWalletMargin(minimum);
        var fee = DigiDollarConsensus.MinDdTxFee;
        return new MintWorkedExample(
            amountCents, tier, t.LockBlocks, t.RatioPercent, health,
            CollateralCalculator.FactorBps(health), CollateralCalculator.EffectiveRatio(t, health), priceMicroUsd,
            minimum, wallet, fee, wallet + fee,
            DigiDollarConsensus.UnlockHeight(SampleTipHeight, t),
            (int)Math.Round(t.LockBlocks * SecondsPerBlock / 86_400),
            DigiDollarConsensus.MintLockConfirmationBufferBlocks);
    }

    public static RedeemWorkedExample Redeem(long principalCents, int health)
    {
        var required = EmergencyBurnCalculator.Required(principalCents, health);
        return new RedeemWorkedExample(principalCents, health, health < 100, EmergencyBurnCalculator.RatioBps(health), required,
            required - principalCents, EmergencyBurnCalculator.Cap(principalCents), DigiDollarConsensus.MinDdTxFee);
    }

    /// <summary>The health factor's bands, from no extra (150% and up) to double (under 110%).</summary>
    public static IReadOnlyList<(int FromHealth, int ToHealth, int FactorBps)> HealthFactorBands() =>
    [
        (150, 30_000, CollateralCalculator.FactorBps(150)),
        (120, 149, CollateralCalculator.FactorBps(120)),
        (110, 119, CollateralCalculator.FactorBps(110)),
        (0, 109, CollateralCalculator.FactorBps(0)),
    ];

    /// <summary>The emergency rule's bands: at 100% and up the burn is the amount minted; below, it is that ÷ the ratio.</summary>
    public static IReadOnlyList<(int FromHealth, int ToHealth, int RatioBps)> EmergencyBands() =>
    [
        (100, 30_000, EmergencyBurnCalculator.RatioBps(100)),
        (95, 99, EmergencyBurnCalculator.RatioBps(95)),
        (90, 94, EmergencyBurnCalculator.RatioBps(90)),
        (85, 89, EmergencyBurnCalculator.RatioBps(85)),
        (0, 84, EmergencyBurnCalculator.RatioBps(0)),
    ];

    public static IReadOnlyList<LockTier> StandardTiers() => DigiDollarConsensus.AllTiers.Where(t => t.Index > 0).ToList();

    public static LockTier TrialTier() => DigiDollarConsensus.TierByIndex(0)!;

    /// <summary>When a lock of <paramref name="tier"/> started today would open, at 15 seconds a block (with the 100-block window).</summary>
    public static TimeSpan UnlockAfter(int tier) =>
        DigiDollarConsensus.TierByIndex(tier) is { } t
            ? TimeSpan.FromSeconds((t.LockBlocks + DigiDollarConsensus.MintLockConfirmationBufferBlocks) * SecondsPerBlock)
            : TimeSpan.Zero;

    /// <summary>A sample quote for the real mint screens' display components. It covers itself and reads no wallet.</summary>
    public static MintQuote ToSampleQuote(MintWorkedExample ex)
    {
        var source = new CollateralQuote(ex.AmountCents, ex.Tier, ex.PriceMicroUsd, ex.Health, ex.FactorBps, ex.EffectiveRatioPercent,
            ex.MinimumSats, ex.WalletSats, SampleTipHeight);
        return new MintQuote(ex.AmountCents, ex.Tier, ex.WalletSats, ex.FeeSats, ex.TotalSats, ex.UnlockHeight,
            UnlockDateEstimate: DateTimeOffset.UnixEpoch, ex.PriceMicroUsd, ex.Health, SampleTipHeight,
            source.UsableUntilHeight, FundsCover: true, ShortfallSats: 0, source, AvailableSats: 0, HeldSats: 0);
    }

    /// <summary>A sample redeem for the real redeem pricing component: no inputs, no real vault.</summary>
    public static PreparedRedeem ToSampleRedeem(RedeemWorkedExample ex, MintWorkedExample mint) => new()
    {
        Vault = new VaultKey("sample", 0),
        BurnCents = ex.RequiredBurnCents,
        RequiredBurnCents = ex.RequiredBurnCents,
        Emergency = ex.Emergency,
        ErrRatioBps = ex.RatioBps,
        Health = ex.Health,
        FeeSats = ex.FeeSats,
        CollateralReturnSats = mint.WalletSats,
        DdChangeCents = 0,
        DdInputs = [],
        FeeInputs = [],
        ComputedAtHeight = SampleTipHeight,
    };
}

/// <summary>The guide's number formats: the same as the real DigiDollar screens (DigiDollarFormat), with no services.</summary>
public static class GuideFormat
{
    public static string Usd(long cents, System.Globalization.CultureInfo culture) => DigiDollarFormat.Usd(cents, culture);

    /// <summary>Whole dollars when there are no cents ($100, $1,000), as on the Amount step.</summary>
    public static string UsdShort(long cents, System.Globalization.CultureInfo culture) =>
        "$" + (cents / 100m).ToString(cents % 100 == 0 ? "#,##0" : "#,##0.00", culture);

    public static string Dgb(long sats, System.Globalization.CultureInfo culture) =>
        (sats / 100_000_000m).ToString("#,##0.##", culture) + " DGB";

    public static string Price(long microUsd, System.Globalization.CultureInfo culture) =>
        "$" + (microUsd / 1_000_000m).ToString("0.######", culture);
}
