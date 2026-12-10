using DigiByte.Wallet.Services;

namespace DigiByte.Web.Services;

/// <summary>Which real actions the DigiDollar guide offers (spec 040 data-model "GuideAvailability").</summary>
public enum GuideAvailability
{
    /// <summary>DigiDollar is switched off, or the network is not mainnet or testnet: real actions hidden, a banner shown.</summary>
    Off,

    /// <summary>Minting is not released: "Mint for real" becomes a paused note; "See my vaults" stays.</summary>
    MintPaused,

    /// <summary>The unlocked wallet has no recovery phrase: both actions become the recovery-phrase note.</summary>
    NeedsSeedWallet,

    /// <summary>Both actions shown. No wallet or a locked wallet is sent to welcome or unlock by the real screens' guard.</summary>
    Available,
}

/// <summary>
/// The guide's availability (FR-003a, FR-012, FR-012a). Pure. Uses the release switches only: the Labs mint switch is not read
/// (spec assumption "Mint for real follows the mint release switch").
/// </summary>
public static class DigiDollarGuideAvailability
{
    public static GuideAvailability Evaluate(DigiDollarFeatureFlag flag, string? network, bool walletUnlocked, DdWalletKind kind)
    {
        ArgumentNullException.ThrowIfNull(flag);
        if (!flag.ViewEnabled || !DigiDollarVisibility.IsSupportedNetwork(network)) return GuideAvailability.Off;
        if (walletUnlocked && kind != DdWalletKind.Seed) return GuideAvailability.NeedsSeedWallet;
        if (!flag.MintEnabled) return GuideAvailability.MintPaused;
        return GuideAvailability.Available;
    }
}

/// <summary>
/// The only wallet facts the guide may read (FR-012a): whether a wallet is unlocked, and what kind it is. Never its keys,
/// addresses, balances or vaults.
/// </summary>
public interface IGuideWalletPresence
{
    bool IsUnlocked { get; }

    DdWalletKind Kind { get; }
}

public sealed class GuideWalletPresence(WalletService wallet) : IGuideWalletPresence
{
    public bool IsUnlocked => wallet.IsUnlocked;

    public DdWalletKind Kind => DigiDollarVisibility.KindFromWalletType(wallet.ActiveWallet?.WalletType);
}
