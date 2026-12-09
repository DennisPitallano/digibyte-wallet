using DigiByte.Crypto.DigiDollar.Models;

namespace DigiByte.Wallet.Models;

// DigiDollar mint and redeem models (specs/016-digidollar-mint-redeem-service/data-model.md).
// Amounts are integers: DGB in satoshis, DigiDollar in cents. None of these types holds a private key, seed, password or
// WIF (FR-032): persisted records carry txids, raw signed transactions, key indexes, public keys, amounts and heights only.

// ------------------------------------------------------------------ quote and mint

/// <summary>A checked quote with the wallet's context (in memory only; data-model.md "MintQuote").</summary>
public sealed record MintQuote(
    /// <summary>10,000–10,000,000 ¢.</summary>
    long AmountCents,
    /// <summary>Tier 0–9.</summary>
    int Tier,
    /// <summary>The node's wallet collateral (with Core's 1% margin), checked by <c>CollateralCalculator.CheckQuote</c>.</summary>
    long CollateralSats,
    /// <summary>The estimate shown before build: 10,000,000 sats (the 0.1 DGB floor). The actual fee is reported after build.</summary>
    long FeeSats,
    /// <summary>Collateral + fee.</summary>
    long TotalSats,
    /// <summary>Quote height + the tier's lock blocks + 100 (the build height is not known yet).</summary>
    int UnlockHeight,
    /// <summary>At 15 seconds a block.</summary>
    DateTimeOffset UnlockDateEstimate,
    long PriceMicroUsd,
    int Health,
    int Height,
    /// <summary>Height + 4.</summary>
    int UsableUntilHeight,
    /// <summary>Unreserved confirmed DGB covers <see cref="TotalSats"/>.</summary>
    bool FundsCover,
    long ShortfallSats,
    CollateralQuote Source,
    /// <summary>Confirmed DGB free to mint with: what <see cref="FundsCover"/> was checked against.</summary>
    long AvailableSats = 0,
    /// <summary>Confirmed DGB held by mints, redeems or sends still waiting for a block (free again once they are in one).</summary>
    long HeldSats = 0);

public enum MintAttemptState
{
    Pending,
    Mined,
    Expired,
}

public enum MintExpiredReason
{
    WindowPassed,
    DoubleSpent,
}

/// <summary>A mint this device signed and broadcast (persisted; data-model.md "MintAttempt").</summary>
public sealed record MintAttempt
{
    public required string Txid { get; init; }

    /// <summary>The signed mint, kept for the single rebroadcast. Public data only.</summary>
    public required string RawTxHex { get; init; }

    /// <summary>Index on the external DigiDollar chain.</summary>
    public required int OwnerIndex { get; init; }

    public required int OwnerCoinType { get; init; }

    /// <summary>The x-only owner key (lowercase hex): public, and what the node's by-owner read is keyed on.</summary>
    public required string OwnerKeyHex { get; init; }

    public required long AmountCents { get; init; }

    public required int Tier { get; init; }

    public required long CollateralSats { get; init; }

    public required long FeeSats { get; init; }

    public required int BuildHeight { get; init; }

    public required int UnlockHeight { get; init; }

    /// <summary>Build height + 100: the last height the mint can be mined at.</summary>
    public required int LastMinableHeight { get; init; }

    /// <summary>Reserved until the attempt is mined or expired.</summary>
    public required IReadOnlyList<DdOutpoint> SpentCoins { get; init; }

    /// <summary>Once at most (research R6).</summary>
    public bool Rebroadcasted { get; init; }

    public MintAttemptState State { get; init; } = MintAttemptState.Pending;

    public MintExpiredReason? ExpiredReason { get; init; }

    public required DateTimeOffset CreatedAt { get; init; }

    /// <summary>The collateral is always the mint's first output.</summary>
    public const int CollateralVout = 0;
}

// ------------------------------------------------------------------ vaults

public enum VaultState
{
    Pending,
    Open,
    Unlockable,
    RedeemPending,
    Redeemed,
    Expired,
}

/// <summary>A vault as the wallet shows it (data-model.md "Vault"). Keyed by (<see cref="MintTxid"/>, <see cref="CollateralVout"/>).</summary>
public sealed record Vault
{
    public required string MintTxid { get; init; }

    public required int CollateralVout { get; init; }

    public required VaultState State { get; init; }

    public required long CollateralSats { get; init; }

    public required long PrincipalCents { get; init; }

    public required int Tier { get; init; }

    public required int UnlockHeight { get; init; }

    public int BlocksToUnlock { get; init; }

    public int? MintHeight { get; init; }

    public string? RedeemTxid { get; init; }

    public int? RedeemHeight { get; init; }

    public string? PendingRedeemTxid { get; init; }

    /// <summary>When the mint block was made; null while unmined or when the node API doesn't say.</summary>
    public DateTimeOffset? MintTime { get; init; }

    /// <summary>The oracle DGB price at the mint block, micro-USD (1,000,000 = $1.00); null when unknown.</summary>
    public long? MintPriceMicroUsd { get; init; }

    /// <summary>The oracle DGB price at the redeem block, micro-USD; null until redeemed, or when unknown.</summary>
    public long? RedeemPriceMicroUsd { get; init; }

    public required string OwnerKeyHex { get; init; }

    public required int OwnerIndex { get; init; }

    public required int OwnerCoinType { get; init; }

    /// <summary>(tip − mint height) / (unlock − mint height), clamped 0–100.</summary>
    public int ProgressPercent { get; init; }

    /// <summary>Set for an expired mint attempt (shown in "Didn't go through", never as a vault).</summary>
    public MintExpiredReason? ExpiredReason { get; init; }

    /// <summary>For a mint this device sent: when it was signed and sent (tells failed attempts of the same amount apart).</summary>
    public DateTimeOffset? AttemptedAt { get; init; }

    /// <summary>Set for a vault minted in DigiByte Core and watched by its public key: shown, never redeemed here.</summary>
    public string? CoreWatchId { get; init; }

    /// <summary>For a Core vault: the branch (<c>/0</c> or <c>/1</c>) its owner key is on; <see cref="OwnerIndex"/> is its index.</summary>
    public int CoreBranch { get; init; }

    public bool WatchOnly => CoreWatchId is not null;

    public VaultKey Key => new(MintTxid, CollateralVout);
}

public readonly record struct VaultKey(string MintTxid, int CollateralVout);

/// <summary>The last good vault list (persisted). <see cref="Stale"/> is set when the latest read failed (FR-018).</summary>
public sealed record VaultCache(
    IReadOnlyList<Vault> Vaults,
    int Height,
    DateTimeOffset? LastConfirmedAt,
    bool Stale = false,
    MintUnavailable? StaleCause = null);

/// <summary>DGB locked and DigiDollar minted across Open and Unlockable vaults (FR-019).</summary>
public readonly record struct MintTotals(long DgbLockedSats, long DdMintedCents);

// ------------------------------------------------------------------ redeem

/// <summary>A DigiDollar output chosen to burn: public data (outpoint, owner address, cents).</summary>
public sealed record RedeemDdInput(string Txid, int Vout, string Address, long AmountCents, string ScriptPubKeyHex);

/// <summary>A DGB coin chosen to pay the redeem fee.</summary>
public sealed record RedeemFeeInput(string Txid, int Vout, long ValueSats);

/// <summary>What a redeem will do, computed before anything is signed (in memory only; FR-025).</summary>
public sealed record PreparedRedeem
{
    public required VaultKey Vault { get; init; }

    /// <summary>At least the requirement: the requirement plus any unavoidable change under 100 ¢.</summary>
    public required long BurnCents { get; init; }

    public required long RequiredBurnCents { get; init; }

    public long ExtraBurnCents => BurnCents - RequiredBurnCents;

    public required bool Emergency { get; init; }

    public required int ErrRatioBps { get; init; }

    public required int Health { get; init; }

    /// <summary>The builder's fee at 35,000,000 sat/kB with the 0.1 DGB floor.</summary>
    public required long FeeSats { get; init; }

    /// <summary>The vault's full collateral.</summary>
    public required long CollateralReturnSats { get; init; }

    /// <summary>0 or at least 100.</summary>
    public required long DdChangeCents { get; init; }

    public required IReadOnlyList<RedeemDdInput> DdInputs { get; init; }

    public required IReadOnlyList<RedeemFeeInput> FeeInputs { get; init; }

    /// <summary>Rebuilt at confirm if the tip is more than 4 blocks past this.</summary>
    public required int ComputedAtHeight { get; init; }
}

/// <summary>A broadcast redeem (persisted). Removed when the node shows the vault redeemed, or on reject.</summary>
public sealed record PendingRedeem
{
    public required string Txid { get; init; }

    public required string RawTxHex { get; init; }

    public required VaultKey Vault { get; init; }

    public required long BurnCents { get; init; }

    public required IReadOnlyList<DdOutpoint> ReservedDdInputs { get; init; }

    public required IReadOnlyList<DdOutpoint> ReservedFeeInputs { get; init; }

    public required int BroadcastHeight { get; init; }

    public bool Rebroadcasted { get; init; }
}

/// <summary>An unlock-day reminder for one vault (persisted). Shown once, when the vault first turns Unlockable.</summary>
public sealed record UnlockReminder(VaultKey Vault, bool Enabled = true, DateTimeOffset? ShownAt = null);

// ------------------------------------------------------------------ results (contracts/mint-service.md)

public enum MintRefusalReason
{
    WalletNotSupported,
    AmountOutOfRange,
    UnknownTier,
    InsufficientDgb,

    /// <summary>20 unused DigiDollar keys in a row past the last used one (FR-012).</summary>
    OwnerKeyGap,
    NotUnlocked,
    Redeemed,
    RedeemPending,
    NotMined,
    EmergencyRatioUnavailable,
    BurnMismatch,
    InsufficientDd,
    NoFeeCoins,

    /// <summary>Any other spec 015 builder refusal; <see cref="MintRefusal.Code"/> carries its code.</summary>
    BuilderRefused,
}

/// <param name="RequiredCents">For <see cref="MintRefusalReason.InsufficientDd"/>: the DigiDollar the redeem needs, which is more
/// than the vault minted when network health is under 100%.</param>
/// <param name="Health">For <see cref="MintRefusalReason.InsufficientDd"/>: the network health the requirement was read at.</param>
public sealed record MintRefusal(MintRefusalReason Reason, long? ShortfallSats = null, long? ShortfallCents = null, string? Code = null,
    long? RequiredCents = null, int? Health = null);

public abstract record QuoteResult
{
    private QuoteResult() { }

    public sealed record Quoted(MintQuote Quote) : QuoteResult;

    /// <summary>The node's restriction (<c>restricted:&lt;reason&gt;</c>) or the failed check, with no figures.</summary>
    public sealed record NoQuote(string Reason) : QuoteResult;

    public sealed record Refused(MintRefusal Refusal) : QuoteResult;

    public sealed record Unavailable(MintUnavailable Cause) : QuoteResult;
}

public abstract record MintResult
{
    private MintResult() { }

    public sealed record Minted(MintAttempt Attempt) : MintResult;

    public sealed record QuoteExpired : MintResult;

    /// <summary>The DGB is in too many small coins for one mint (FR-010): merge with the Consolidate tool, then quote again.</summary>
    public sealed record MergeNeeded(int CoinCount, long TotalSats) : MintResult;

    public sealed record Rejected(string NodeReason) : MintResult;

    public sealed record Refused(MintRefusal Refusal) : MintResult;

    public sealed record Unavailable(MintUnavailable Cause) : MintResult;
}

/// <summary>The vault list, including expired attempts (state <see cref="VaultState.Expired"/>).</summary>
public sealed record VaultList(
    IReadOnlyList<Vault> Vaults,
    bool Stale,
    MintUnavailable? StaleCause,
    DateTimeOffset? LastConfirmedAt,
    int Height)
{
    public static readonly VaultList Empty = new([], false, null, null, 0);

    /// <summary>Vaults minted in DigiByte Core, watched by public key: shown apart, never in the totals, never redeemed here.</summary>
    public IReadOnlyList<Vault> CoreVaults { get; init; } = [];

    /// <summary>The last read of the Core vaults failed; <see cref="CoreVaults"/> is the last good list.</summary>
    public bool CoreStale { get; init; }

    /// <summary>Why the last Core read failed, when <see cref="CoreStale"/>.</summary>
    public MintUnavailable? CoreStaleCause { get; init; }

    /// <summary>When the node last confirmed the Core vaults.</summary>
    public DateTimeOffset? CoreLastConfirmedAt { get; init; }
}

public abstract record RedeemPrepResult
{
    private RedeemPrepResult() { }

    public sealed record Prepared(PreparedRedeem Redeem) : RedeemPrepResult;

    public sealed record Refused(MintRefusal Refusal) : RedeemPrepResult;

    public sealed record Unavailable(MintUnavailable Cause) : RedeemPrepResult;
}

public abstract record RedeemResult
{
    private RedeemResult() { }

    public sealed record Sent(PendingRedeem Redeem) : RedeemResult;

    /// <summary>The burn rose since the user confirmed (FR-027, FR-028): show the new figures and confirm again.</summary>
    public sealed record RequirementChanged(PreparedRedeem Redeem) : RedeemResult;

    public sealed record Rejected(string NodeReason) : RedeemResult;

    public sealed record Refused(MintRefusal Refusal) : RedeemResult;

    public sealed record Unavailable(MintUnavailable Cause) : RedeemResult;
}
