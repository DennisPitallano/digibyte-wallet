using DigiByte.Crypto.DigiDollar.Models;
using DigiByte.Wallet.Models;

namespace DigiByte.Wallet.Services;

/// <summary>The backend is unreachable, timed out, answered 5xx, or returned something unusable (FR-003).</summary>
public sealed class DdBackendUnavailableException : Exception
{
    public DdBackendUnavailableException(string message, Exception? inner = null) : base(message, inner) { }
}

/// <summary>The backend answered with a client error (400/413) or rejected a broadcast.</summary>
public sealed class DdApiException : Exception
{
    public DdApiException(string code, int statusCode, string? detail = null) : base($"{code} ({statusCode})")
    {
        Code = code;
        StatusCode = statusCode;
        Detail = detail;
    }

    /// <summary>The server's error code (for example <c>invalid_address</c>) or, for a broadcast, the node's reject reason.</summary>
    public string Code { get; }

    public int StatusCode { get; }

    public string? Detail { get; }
}

public readonly record struct DdAmountAt(string Address, long AmountCents);

public sealed record DdHistoryEntry(
    string Txid,
    int? BlockHeight,
    DateTimeOffset? BlockTime,
    int Confirmations,
    long? FeeSats,
    IReadOnlyList<DdAmountAt> DdInputs,
    IReadOnlyList<DdAmountAt> DdOutputs);

public sealed record DdHistoryResult(IReadOnlyList<DdHistoryEntry> Items, string? Next);

public enum DdTxState
{
    Unknown,
    Mempool,
    Confirmed,
}

public readonly record struct DdTxStatusResult(DdTxState State, int Confirmations);

/// <summary>
/// The wallet's view of the NodeApi DigiDollar read surface (contracts/nodeapi-digidollar-read.md).
/// Public chain data only; the wallet never calls a wallet-scoped endpoint, and addresses travel only in POST bodies.
/// </summary>
public interface IDigiDollarNodeApi
{
    /// <summary>Never throws for an unreachable backend: returns <c>Available = false</c> (FR-003).</summary>
    Task<NetworkHealth> GetHealthAsync(CancellationToken ct);

    /// <summary>Unspent DD outputs per address (every requested address has an entry).</summary>
    Task<IReadOnlyDictionary<string, IReadOnlyList<DigiDollarUtxo>>> GetUtxosAsync(
        IReadOnlyCollection<string> addresses, int minConf, CancellationToken ct);

    Task<DdHistoryResult> GetHistoryAsync(
        IReadOnlyCollection<string> addresses, int count, string? before, CancellationToken ct);

    Task<DdTxStatusResult> GetTxStatusAsync(string txid, CancellationToken ct);

    /// <summary>Broadcast a signed raw transaction through the shared endpoint; returns the txid.</summary>
    Task<string> BroadcastAsync(string rawTxHex, CancellationToken ct);

    // Mint and redeem reads (spec 016, contracts/node-api-client.md). Each returns its value, a MintUnavailable cause, or a
    // problem the read reports (missing_field for an estimate, vault_not_found for redeem-needs). 400/413 throw DdApiException.

    /// <summary><c>GET /api/digidollar/collateral/estimate</c>, parsed by <c>CollateralEstimateParser</c> (not yet checked).</summary>
    Task<DdRead<CollateralEstimate>> GetCollateralEstimateAsync(long amountCents, int tier, CancellationToken ct);

    /// <summary><c>POST /api/digidollar/vaults/by-owner</c>, split into calls of at most 200 keys and merged.</summary>
    Task<DdRead<VaultsByOwner>> GetVaultsByOwnerAsync(IReadOnlyList<string> ownerKeys, CancellationToken ct);

    /// <summary><c>GET /api/digidollar/vaults/{txid}/{vout}/redeem-needs</c>.</summary>
    Task<DdRead<RedeemNeeds>> GetRedeemNeedsAsync(string txid, int vout, CancellationToken ct);

    /// <summary>
    /// <c>GET /api/digidollar/stats</c>: the oracle price and whether the next block can price a mint. A backend without a node
    /// (an explorer) has none to give.
    /// </summary>
    Task<DdRead<DigiDollarMint.DdOracleStatus>> GetOracleStatusAsync(CancellationToken ct) =>
        Task.FromResult(DdRead<DigiDollarMint.DdOracleStatus>.Down(MintUnavailable.NoNodeForNetwork));
}
