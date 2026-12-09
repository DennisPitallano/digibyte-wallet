using DigiByte.Crypto.DigiDollar.Models;
using DigiByte.Crypto.Transactions;
using DigiByte.Wallet.Models;

namespace DigiByte.Wallet.Services;

/// <summary>
/// Sends the mint and redeem reads (spec 016), and mint and redeem broadcasts, to the wallet's own node API while every other DigiDollar call
/// stays on the explorer backend.
/// An explorer has no DigiDollar index, collateral estimate or vault view, so with the explorer backend alone minting could only ever answer
/// "no node for this network". The node API serves mainnet only: on any other network the reads go to the inner backend, which answers
/// <see cref="MintUnavailable.NoNodeForNetwork"/> as before (no third-party fallback, spec 016).
/// </summary>
public sealed class NodeApiMintReadsDigiDollarApi(IDigiDollarNodeApi inner, IDigiDollarNodeApi nodeApi, Func<bool> isMainnet) : IDigiDollarNodeApi
{
    public Task<NetworkHealth> GetHealthAsync(CancellationToken ct) => inner.GetHealthAsync(ct);

    public Task<IReadOnlyDictionary<string, IReadOnlyList<DigiDollarUtxo>>> GetUtxosAsync(IReadOnlyCollection<string> addresses, int minConf, CancellationToken ct) =>
        inner.GetUtxosAsync(addresses, minConf, ct);

    public Task<DdHistoryResult> GetHistoryAsync(IReadOnlyCollection<string> addresses, int count, string? before, CancellationToken ct) =>
        inner.GetHistoryAsync(addresses, count, before, ct);

    public Task<DdTxStatusResult> GetTxStatusAsync(string txid, CancellationToken ct) => inner.GetTxStatusAsync(txid, ct);

    /// <summary>
    /// Mints and redeems (first broadcasts and rebroadcasts alike) go to the node API on mainnet: its node runs the DigiByte Core release the
    /// builders were proven against, and it is the node that gave the quote. The explorer's node is not known to accept them. Every other
    /// transaction, DigiDollar sends included, stays on the explorer.
    /// </summary>
    public Task<string> BroadcastAsync(string rawTxHex, CancellationToken ct) =>
        isMainnet() && IsMintOrRedeem(rawTxHex) ? nodeApi.BroadcastAsync(rawTxHex, ct) : inner.BroadcastAsync(rawTxHex, ct);

    /// <summary>Reads the type from the transaction's version (its first four bytes, little-endian). Anything unreadable is not a mint or redeem.</summary>
    internal static bool IsMintOrRedeem(string rawTxHex)
    {
        if (rawTxHex is null || rawTxHex.Length < 8
            || !uint.TryParse(rawTxHex.AsSpan(0, 8), System.Globalization.NumberStyles.AllowHexSpecifier, System.Globalization.CultureInfo.InvariantCulture, out var bigEndian))
            return false;

        var version = System.Buffers.Binary.BinaryPrimitives.ReverseEndianness(bigEndian);
        return DigiDollarScripts.IsDigiDollarVersion(version)
            && DigiDollarScripts.GetTxType(version) is DigiDollarTxType.Mint or DigiDollarTxType.Redeem;
    }

    public Task<DdRead<CollateralEstimate>> GetCollateralEstimateAsync(long amountCents, int tier, CancellationToken ct) =>
        Pick().GetCollateralEstimateAsync(amountCents, tier, ct);

    public Task<DdRead<VaultsByOwner>> GetVaultsByOwnerAsync(IReadOnlyList<string> ownerKeys, CancellationToken ct) =>
        Pick().GetVaultsByOwnerAsync(ownerKeys, ct);

    public Task<DdRead<RedeemNeeds>> GetRedeemNeedsAsync(string txid, int vout, CancellationToken ct) =>
        Pick().GetRedeemNeedsAsync(txid, vout, ct);

    private IDigiDollarNodeApi Pick() => isMainnet() ? nodeApi : inner;
}
