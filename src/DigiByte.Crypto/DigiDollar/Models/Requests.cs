using NBitcoin;

namespace DigiByte.Crypto.DigiDollar.Models;

/// <summary>Everything a mint needs (data-model.md "MintRequest"). Validated by <see cref="MintBuilder"/>.</summary>
public sealed record MintRequest(
    long PrincipalCents,
    int Tier,
    int BuildHeight,
    byte[] OwnerKey,
    CollateralQuote Quote,
    long CollateralSats,
    IReadOnlyList<CoinInput> FundingCoins,
    BitcoinAddress? ChangeAddress,
    DigiDollarNetwork Network);

/// <summary>Everything a redeem needs (data-model.md "RedeemRequest"). Validated by <see cref="RedeemBuilder"/>.</summary>
public sealed record RedeemRequest(
    VaultFacts Vault,
    int BuildHeight,
    int Health,
    long RequiredBurnCents,
    IReadOnlyList<DdCoinInput> DdInputs,
    IReadOnlyList<CoinInput> FeeCoins,
    BitcoinAddress CollateralDestination,
    BitcoinAddress? ChangeAddress,
    DigiDollarNetwork Network,
    /// <summary>
    /// DigiDollar burned on top of the requirement (spec 016 FR-025): only a remainder below the minimum output (100 ¢) that
    /// cannot be returned as change. Consensus accepts a burn of at least the requirement.
    /// </summary>
    long ExtraBurnCents = 0);

/// <summary>The refusal reasons the builders return (data-model.md "MintRequest" and "RedeemRequest").</summary>
public static class RefusalReasons
{
    public const string AmountOutOfRange = "amount_out_of_range";
    public const string DdOutputBelowMinimum = "dd_output_below_minimum";
    public const string UnknownTier = "unknown_tier";
    public const string InvalidBuildHeight = "invalid_build_height";
    public const string InvalidOwnerKey = "invalid_owner_key";
    public const string QuoteMismatch = "quote_mismatch";
    public const string QuoteStale = "quote_stale";
    public const string CollateralBelowRequirement = "collateral_below_requirement";
    public const string MultisigNotSupported = "multisig_not_supported";
    public const string InsufficientFunds = "insufficient_funds";
    public const string NoChangeAddress = "no_change_address";
    public const string WrongNetwork = "wrong_network";
    public const string FeeTooHigh = "fee_too_high";
    public const string NotUnlocked = "not_unlocked";
    public const string BurnMismatch = "burn_mismatch";
    public const string BurnAboveCap = "burn_above_cap";
    public const string DdInputsShort = "dd_inputs_short";
    public const string DdChangeBelowMinimum = "dd_change_below_minimum";
    public const string InsufficientFeeInputs = "insufficient_fee_inputs";
    public const string DuplicateInput = "duplicate_input";
}
