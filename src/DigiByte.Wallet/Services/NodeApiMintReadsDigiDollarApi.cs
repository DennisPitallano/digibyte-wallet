using DigiByte.Crypto.DigiDollar.Models;
using DigiByte.Wallet.Models;

namespace DigiByte.Wallet.Services;

/// <summary>
/// Sends the mint and redeem reads (spec 016) to the wallet's own node API while every other DigiDollar call stays on the explorer backend.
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

    public Task<string> BroadcastAsync(string rawTxHex, CancellationToken ct) => inner.BroadcastAsync(rawTxHex, ct);

    public Task<DdRead<CollateralEstimate>> GetCollateralEstimateAsync(long amountCents, int tier, CancellationToken ct) =>
        Pick().GetCollateralEstimateAsync(amountCents, tier, ct);

    public Task<DdRead<VaultsByOwner>> GetVaultsByOwnerAsync(IReadOnlyList<string> ownerKeys, CancellationToken ct) =>
        Pick().GetVaultsByOwnerAsync(ownerKeys, ct);

    public Task<DdRead<RedeemNeeds>> GetRedeemNeedsAsync(string txid, int vout, CancellationToken ct) =>
        Pick().GetRedeemNeedsAsync(txid, vout, ct);

    private IDigiDollarNodeApi Pick() => isMainnet() ? nodeApi : inner;
}
