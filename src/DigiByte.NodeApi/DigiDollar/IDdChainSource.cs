namespace DigiByte.NodeApi.DigiDollar;

/// <summary>A transaction as delivered by <c>getblock</c> (verbosity 2).</summary>
public sealed record ChainTx(string Txid, uint Version, string Hex, long? FeeSats);

public sealed record ChainBlock(int Height, string Hash, long Time, IReadOnlyList<ChainTx> Txs);

public enum ChainTxState
{
    Unknown,
    Mempool,
    Confirmed,
}

public sealed record ChainTxStatus(ChainTxState State, int Confirmations);

/// <summary>
/// The figures of <c>getprotectionstatus</c> a redeem needs (spec 015, research R10): <c>err.current_ratio</c> (health, %),
/// <c>err.err_ratio_bps</c> and <c>err.required_burn_per_10000</c>. The last two are null while the emergency candidate is
/// active but not ready.
/// </summary>
public sealed record DdProtectionStatus(int Health, int? ErrRatioBps, long? RequiredBurnPer10000);

/// <summary>
/// The slice of the node the DD index needs. Implemented over JSON-RPC in production
/// (<see cref="RpcDdChainSource"/>) and faked in tests.
/// </summary>
public interface IDdChainSource
{
    Task<int> GetTipHeightAsync(CancellationToken ct);

    /// <summary>Best-known chain height from peers (headers); null when unknown.</summary>
    Task<int?> GetNetworkHeightAsync(CancellationToken ct);

    /// <summary>Hash of the block at <paramref name="height"/>, or null when that height does not exist.</summary>
    Task<string?> GetBlockHashAsync(int height, CancellationToken ct);

    Task<ChainBlock> GetBlockAsync(int height, CancellationToken ct);

    Task<IReadOnlyList<string>> GetMempoolTxidsAsync(CancellationToken ct);

    /// <summary>Raw transaction hex from the mempool or txindex; null when not found.</summary>
    Task<string?> GetRawTransactionHexAsync(string txid, CancellationToken ct);

    /// <summary>Mempool/confirmed/unknown status straight from the node (does not depend on the index).</summary>
    Task<ChainTxStatus> GetTxStatusAsync(string txid, CancellationToken ct);

    /// <summary>
    /// The node's <c>getprotectionstatus</c> figures. Throws when the call fails or <c>err.current_ratio</c> is missing,
    /// so no figure is ever guessed.
    /// </summary>
    Task<DdProtectionStatus> GetProtectionStatusAsync(CancellationToken ct) =>
        throw new NotSupportedException("This chain source has no getprotectionstatus.");
}
