using DigiByte.Crypto.Transactions;

namespace DigiByte.Wallet.Services;

/// <summary>
/// Interface for communicating with the DigiByte blockchain
/// via our own node's API.
/// </summary>
public interface IBlockchainService
{
    Task<long> GetBalanceAsync(string address);
    Task<long> GetBalanceAsync(IEnumerable<string> addresses);
    Task<List<UtxoInfo>> GetUtxosAsync(string address);
    Task<List<UtxoInfo>> GetUtxosAsync(IEnumerable<string> addresses);
    Task<string> BroadcastTransactionAsync(byte[] rawTransaction);
    Task<TransactionInfo?> GetTransactionAsync(string txId);

    /// <summary>
    /// True when a source has this transaction, waiting or confirmed. False proves nothing: a source may be down, or not have
    /// heard of it yet. Never throws.
    /// </summary>
    async Task<bool> IsTransactionKnownAsync(string txId)
    {
        try { return (await GetTransactionAsync(txId))?.TxId is { } found && found.Equals(txId, StringComparison.OrdinalIgnoreCase); }
        catch { return false; }
    }

    /// <summary>
    /// Which outputs of this transaction were spent in a block, by output number. One that is missing may still be spent: a source
    /// that can't tell gives none. Never throws.
    /// </summary>
    Task<IReadOnlyDictionary<uint, ConfirmedSpend>> GetConfirmedSpendsAsync(string txId) =>
        Task.FromResult<IReadOnlyDictionary<uint, ConfirmedSpend>>(new Dictionary<uint, ConfirmedSpend>());

    Task<List<TransactionInfo>> GetAddressTransactionsAsync(string address, int skip = 0, int take = 50);

    /// <summary>
    /// Whether this address has ever appeared in a transaction, even if it is empty now. Throws if the source cannot say:
    /// callers decide which addresses count toward the balance, so "unknown" must never read as "unused".
    /// </summary>
    async Task<bool> HasAddressHistoryAsync(string address) =>
        (await GetAddressTransactionsAsync(address, 0, 1)).Count > 0;

    /// <summary>
    /// The address's unspent outputs, which may be none. Throws if the source cannot answer or its reply can't be read: it
    /// never returns an empty list for a failure, so an outage can't read as a spent coin (FR-007, FR-013). Not cached.
    /// </summary>
    Task<List<UtxoInfo>> GetVerifiedUtxosAsync(string address) => GetUtxosAsync(address);

    /// <summary>
    /// <see cref="GetVerifiedUtxosAsync(string)"/> for many addresses, keyed by address: every address is in the answer, with
    /// its outputs or none. The same guarantee: a failure for any address throws, never reads as no coins. By default one read per
    /// address; the node overrides it, since each of its reads walks the whole UTXO set and it runs one at a time.
    /// </summary>
    async Task<IReadOnlyDictionary<string, List<UtxoInfo>>> GetVerifiedUtxosBatchAsync(
        IReadOnlyCollection<string> addresses, CancellationToken ct = default)
    {
        using var gate = new SemaphoreSlim(10);
        var reads = addresses.Distinct(StringComparer.Ordinal).Select(async address =>
        {
            await gate.WaitAsync(ct);
            try { return (address, Utxos: await GetVerifiedUtxosAsync(address)); }
            finally { gate.Release(); }
        });
        return (await Task.WhenAll(reads)).ToDictionary(r => r.address, r => r.Utxos, StringComparer.Ordinal);
    }

    Task<decimal> GetFeeRateAsync();
    Task<decimal> GetDgbPriceAsync(string fiatCurrency = "USD");
    Task<int> GetBlockHeightAsync();

    /// <summary>
    /// Every transaction of the address, however many (spec 031, research R1): no per-address cap, and a failed page throws
    /// instead of returning a partial or empty list. Not cached. Sources that cannot list full history (the node) keep this
    /// default, and <see cref="FallbackBlockchainService"/> skips them.
    /// </summary>
    Task<List<TransactionInfo>> GetCompleteAddressHistoryAsync(string address, CancellationToken ct = default) =>
        Task.FromException<List<TransactionInfo>>(new NotSupportedException($"{GetType().Name} cannot read complete history."));

    /// <summary>
    /// One price per day for <paramref name="asset"/> (<c>dgb</c> or <c>dd</c>) in <paramref name="fiatCurrency"/>, for the
    /// days <paramref name="from"/>..<paramref name="to"/> (spec 031, contracts/price-range-api.md). Never throws for an
    /// upstream failure: it returns an empty series with <see cref="Export.DailyPriceSeries.Failed"/> set.
    /// </summary>
    Task<Export.DailyPriceSeries> GetDailyPricesAsync(string fiatCurrency, string asset, DateOnly from, DateOnly to,
        CancellationToken ct = default) =>
        Task.FromResult(Export.DailyPriceSeries.Empty(fiatCurrency, Export.PriceBasis.Native, from, to, failed: true));
}

/// <summary>The transaction that spent an output, and the block it is in.</summary>
public sealed record ConfirmedSpend(string TxId, int BlockHeight);

public class UtxoInfo
{
    public required string TxId { get; init; }
    public required uint OutputIndex { get; init; }
    public required long AmountSatoshis { get; init; }
    public required string ScriptPubKey { get; init; }
    public required int Confirmations { get; init; }
}

public class TransactionInfo
{
    public required string TxId { get; init; }
    public required int Confirmations { get; init; }
    public required DateTime Timestamp { get; init; }
    public required long FeeSatoshis { get; init; }
    public required List<TxInput> Inputs { get; init; }
    public required List<TxOutput> Outputs { get; init; }
}

public class TxInput
{
    public required string Address { get; init; }
    public required long AmountSatoshis { get; init; }
}

public class TxOutput
{
    public required string Address { get; init; }
    public required long AmountSatoshis { get; init; }
    public required uint Index { get; init; }
    public string? ScriptHex { get; init; }
}
