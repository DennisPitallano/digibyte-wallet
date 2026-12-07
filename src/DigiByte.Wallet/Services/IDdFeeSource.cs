using NBitcoin;

namespace DigiByte.Wallet.Services;

/// <summary>A P2WPKH DGB output of the active wallet that can pay a DigiDollar transaction fee, with its signing key.</summary>
public sealed record DdFeeUtxo(string Txid, uint Vout, long ValueSats, int Confirmations, Key PrivateKey);

/// <summary>
/// The DGB side of a DigiDollar send: DigiDollar fees are paid in DGB (spec assumptions), from the wallet's own
/// DGB outputs. Implemented by <c>WalletService</c>; a seam so the DigiDollar service stays testable.
/// </summary>
public interface IDdFeeSource
{
    /// <summary>
    /// Spendable P2WPKH DGB outputs of the active seed-based wallet, with their keys. Throws
    /// <see cref="DdBackendUnavailableException"/> when any address can't be read: an address that couldn't be checked is never
    /// read as empty, so a fee, a quote or a double-spent verdict is never decided on missing coins.
    /// </summary>
    Task<IReadOnlyList<DdFeeUtxo>> GetFeeUtxosAsync(CancellationToken ct);

    /// <summary>The script that receives the leftover DGB after the fee.</summary>
    Task<Script> GetDgbChangeScriptAsync(CancellationToken ct);

    /// <summary>
    /// A transaction paying <see cref="GetDgbChangeScriptAsync"/> was broadcast, so the next one needs a new script.
    /// Called after the broadcast, when the send can no longer be undone: it must not fail the send.
    /// </summary>
    Task MarkDgbChangeUsedAsync();

    /// <summary>
    /// <paramref name="count"/> new P2WPKH scripts on the internal (change) chain, saved as handed out before this returns, so a
    /// script is never given twice even if the transaction that pays it is never sent (spec 016: mint change, returned collateral).
    /// </summary>
    Task<IReadOnlyList<Script>> GetFreshInternalScriptsAsync(int count, CancellationToken ct);
}
