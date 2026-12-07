using NBitcoin;

namespace DigiByte.Crypto.DigiDollar.Models;

/// <summary>The zero-value DigiDollar output a mint creates: its index, the tweaked key it pays and its cents.</summary>
public sealed record DdOutputRef(int Vout, string TweakedKeyHex, long Cents);

/// <summary>What <see cref="VaultReader"/> returns for a mint (data-model.md "VaultFacts"). Keys are lowercase hex.</summary>
public sealed record VaultFacts(
    uint256 MintTxid,
    OutPoint CollateralOutpoint,
    long CollateralSats,
    long PrincipalCents,
    int Tier,
    int UnlockHeight,
    string OwnerKeyHex,
    DdOutputRef DdOutput,
    DigiDollarNetwork Network);

/// <summary>
/// What <see cref="VaultReader"/> returns for a redeem (data-model.md "RedeemFacts"). <see cref="DdBurnedCents"/> is null
/// when the caller didn't supply the DigiDollar input amounts, which a raw transaction doesn't carry.
/// </summary>
public sealed record RedeemFacts(
    uint256 RedeemTxid,
    OutPoint ClosedOutpoint,
    long? DdBurnedCents,
    long DdChangeCents,
    long CollateralReturnSats,
    uint LockTime);
