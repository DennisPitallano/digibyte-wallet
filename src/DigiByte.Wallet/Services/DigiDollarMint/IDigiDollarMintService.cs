using DigiByte.Wallet.Models;

namespace DigiByte.Wallet.Services.DigiDollarMint;

/// <summary>Progress of the vault restore search (FR-017): how many owner keys were checked and how many vaults were found.</summary>
public readonly record struct VaultRestoreProgress(int KeysChecked, int VaultsFound);

/// <summary>
/// The vault calls the DigiDollar refresh runs after its own (FR-016, FR-017), so the send service needs no more of the mint
/// service than this.
/// </summary>
public interface IDdVaultRefresher
{
    /// <summary>Read the vaults from the node; also watches pending mint attempts and redeems.</summary>
    Task<VaultList> RefreshVaultsAsync(CancellationToken ct = default);

    /// <summary>Search this wallet's DigiDollar keys for vaults (after a restore, or on another device).</summary>
    Task<VaultList> RestoreVaultsAsync(IProgress<VaultRestoreProgress>? progress = null, CancellationToken ct = default);
}

/// <summary>
/// Minting and redeeming DigiDollar from this wallet (specs/016-digidollar-mint-redeem-service/contracts/mint-service.md).
/// Every call returns a result: an expected outcome is never thrown. Exceptions are for bugs and cancellation only.
/// No call takes a fee, a fee rate or a destination address: the fee is Core's policy fee, change and returned collateral go
/// to this wallet's own fresh internal scripts.
/// </summary>
public interface IDigiDollarMintService : IDdVaultRefresher
{
    /// <summary>A checked quote for <paramref name="amountCents"/> (10,000–10,000,000 ¢) locked in <paramref name="tier"/> (0–9).</summary>
    /// <param name="progress">Told each <see cref="QuotePhase"/> as it starts, so a screen can show what the wait is for.</param>
    Task<QuoteResult> GetQuoteAsync(long amountCents, int tier, CancellationToken ct = default, IProgress<QuotePhase>? progress = null);

    /// <summary>Build, sign and broadcast a mint from a quote that is still usable.</summary>
    Task<MintResult> MintAsync(MintQuote quote, CancellationToken ct = default);

    /// <summary>The vault list from the saved cache, with no network call.</summary>
    Task<VaultList> GetVaultsAsync(CancellationToken ct = default);

    /// <summary>The newest mint this wallet sent (saved, any state), with no network call: a reload mid-seal picks it up again.</summary>
    Task<MintAttempt?> GetLatestMintAttemptAsync(CancellationToken ct = default);

    /// <summary>
    /// DigiDollar burned by redeems sent but not yet in a block (saved, no network call): still in the confirmed balance, so
    /// "DigiDollar after" on another redeem takes them off too.
    /// </summary>
    Task<long> GetPendingRedeemBurnCentsAsync(CancellationToken ct = default);

    // RefreshVaultsAsync and RestoreVaultsAsync come from IDdVaultRefresher.

    /// <summary>What redeeming the vault takes now, computed and checked before anything is signed.</summary>
    Task<RedeemPrepResult> PrepareRedeemAsync(VaultKey vault, CancellationToken ct = default);

    /// <summary>Sign and broadcast a prepared redeem; re-checks the requirement first.</summary>
    Task<RedeemResult> RedeemAsync(PreparedRedeem redeem, CancellationToken ct = default);

    /// <summary>DGB locked and DigiDollar minted across Open and Unlockable vaults, from the last list read.</summary>
    MintTotals GetTotals();

    /// <summary>Whether this wallet's labs mint switch is on (false for a wallet that cannot mint).</summary>
    Task<bool> GetLabsMintEnabledAsync(CancellationToken ct = default);

    /// <summary>Turn this wallet's labs mint switch on or off (FR-041).</summary>
    Task SetLabsMintEnabledAsync(bool enabled, CancellationToken ct = default);

    /// <summary>Turn one vault's unlock-day reminder on or off.</summary>
    Task SetReminderAsync(VaultKey vault, bool enabled, CancellationToken ct = default);

    /// <summary>Whether one vault's unlock-day reminder is on: on unless it was turned off.</summary>
    Task<bool> IsReminderOnAsync(VaultKey vault, CancellationToken ct = default) => Task.FromResult(true);

    /// <summary>Vaults that turned Unlockable since the last call and whose reminder is on; each is returned once.</summary>
    Task<IReadOnlyList<Vault>> TakeDueRemindersAsync(CancellationToken ct = default);

    /// <summary>
    /// Watch the DigiByte Core accounts in Core's <c>listdescriptors</c> output and find their vaults (shown, never redeemed
    /// here). Text holding a private key is refused and nothing of it is kept.
    /// </summary>
    Task<CoreWatchResult> AddCoreWatchAsync(string coreOutput, CancellationToken ct = default);

    /// <summary>Stop watching one DigiByte Core account.</summary>
    Task<VaultList> RemoveCoreWatchAsync(string id, CancellationToken ct = default);

    /// <summary>The DigiByte Core accounts watched on this wallet (saved, no network call).</summary>
    Task<IReadOnlyList<CoreWatch>> GetCoreWatchesAsync(CancellationToken ct = default);

    /// <summary>Raised after any call that changes the saved mint state (labs switch, attempts, vaults).</summary>
    event Action? Changed;
}

/// <summary>The parts of a quote, in order: the node's estimate, the wallet's own check of it, then counting the wallet's DGB.</summary>
public enum QuotePhase
{
    /// <summary>Asking the node how much DGB the mint must lock.</summary>
    AskingNode,

    /// <summary>Checking the node's answer against the wallet's own arithmetic.</summary>
    CheckingQuote,

    /// <summary>Listing the wallet's confirmed DGB coins: the slow part on a wallet with many addresses.</summary>
    CountingDgb,
}
