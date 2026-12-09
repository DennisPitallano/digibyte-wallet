using DigiByte.Crypto.DigiDollar.Models;
using DigiByte.Crypto.Transactions;
using DigiByte.Wallet.Models;

namespace DigiByte.Wallet.Services;

/// <summary>
/// Sends the mint and redeem reads (spec 016) to the wallet's own node API, and uses that node as the fallback for mint and redeem broadcasts
/// the explorer could not take. Every other DigiDollar call stays on the explorer backend.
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
    /// Every broadcast goes to the explorer first. On mainnet a mint or redeem (first broadcasts and rebroadcasts alike) that the explorer
    /// could not take, because it was unreachable or its node refused it, is sent again through the node API: the node that gave the quote,
    /// whose oracle state the mint was built against. The explorer's node runs DigiByte Core's DigiDollar mempool rules (checked 2026-12-09 by
    /// re-sending mined mainnet mints: it answers with the same DigiDollar reject reasons as ours), so the node is only the fallback.
    /// <list type="bullet">
    /// <item>If the node says the transaction is already in its mempool or in the chain, it is on the network (the explorer may have taken it
    /// before its answer was lost): that counts as sent and returns its txid.</item>
    /// <item>If the node refuses it too, the node's reject is thrown: it carries the node's reason (the explorer reports only
    /// <c>broadcast_rejected</c>), which the redeem needs to spot a burn that rose (FR-028).</item>
    /// <item>If the node is unreachable as well, the explorer's own failure is thrown, as without the fallback.</item>
    /// </list>
    /// DigiDollar sends, plain DGB and anything on another network go to the explorer only, as before.
    /// </summary>
    public async Task<string> BroadcastAsync(string rawTxHex, CancellationToken ct)
    {
        if (!isMainnet() || !IsMintOrRedeem(rawTxHex))
            return await inner.BroadcastAsync(rawTxHex, ct);

        try
        {
            return await inner.BroadcastAsync(rawTxHex, ct);
        }
        catch (Exception first) when (first is DdApiException or DdBackendUnavailableException)
        {
            try
            {
                return await nodeApi.BroadcastAsync(rawTxHex, ct);
            }
            catch (DdApiException rejected) when (MeansAlreadyOnTheNetwork(rejected) && TxidOf(rawTxHex) is { } txid)
            {
                return txid;
            }
            catch (DdBackendUnavailableException)
            {
                throw first;
            }
        }
    }

    /// <summary>Node rejects that mean the transaction is already out (Core's <c>txn-already-in-mempool</c>, <c>txn-already-known</c>, -27).</summary>
    internal static readonly IReadOnlyList<string> AlreadyOnTheNetwork =
        ["txn-already-in-mempool", "txn-already-known", "already in block chain", "outputs already in utxo set"];

    internal static bool MeansAlreadyOnTheNetwork(DdApiException e) =>
        AlreadyOnTheNetwork.Any(a => e.Code.Contains(a, StringComparison.OrdinalIgnoreCase)
                                     || (e.Detail?.Contains(a, StringComparison.OrdinalIgnoreCase) ?? false));

    private static string? TxidOf(string rawTxHex)
    {
        try { return NBitcoin.Transaction.Parse(rawTxHex, NBitcoin.Network.Main).GetHash().ToString(); }
        catch (FormatException) { return null; }
        catch (ArgumentException) { return null; }
    }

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

    public Task<DdRead<DigiDollarMint.DdOracleStatus>> GetOracleStatusAsync(CancellationToken ct) => Pick().GetOracleStatusAsync(ct);

    private IDigiDollarNodeApi Pick() => isMainnet() ? nodeApi : inner;
}
