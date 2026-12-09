using DigiByte.Crypto.DigiDollar;
using DigiByte.Crypto.DigiDollar.Models;
using Microsoft.Extensions.Logging.Abstractions;
using NBitcoin;

namespace DigiByte.NodeApi.DigiDollar;

/// <summary>
/// Walks the chain from the DD start height into the <see cref="DdIndexStore"/>: selects DigiDollar transactions
/// (nVersion low 16 bits = 0x0770), decodes their outputs, marks spends, and handles reorgs by rolling back to the
/// fork point (hash mismatch at the last indexed height). Mints and redeems are also read by the shared
/// <see cref="VaultReader"/> into the vault table (spec 015, research R9).
/// </summary>
public sealed class DdIndexSync
{
    private readonly DdIndexStore _store;
    private readonly IDdChainSource _source;
    private readonly Network _network;
    private readonly DigiDollarNetwork _ddNetwork;
    private readonly int _startHeight;
    private readonly ILogger _logger;

    public DdIndexSync(DdIndexStore store, IDdChainSource source, Network network, int startHeight, ILogger? logger = null)
    {
        _store = store;
        _source = source;
        _network = network;
        _ddNetwork = DigiDollarConsensus.For(network);
        _startHeight = startHeight;
        _logger = logger ?? NullLogger.Instance;
    }

    /// <summary>Index up to <paramref name="maxBlocks"/> new blocks. Returns how many blocks were applied.</summary>
    public async Task<int> SyncAsync(int maxBlocks, CancellationToken ct)
    {
        await HandleReorgAsync(ct);

        var tip = await _source.GetTipHeightAsync(ct);
        var state = _store.GetState();
        var next = state.LastHeight is { } last ? last + 1 : _startHeight;
        var applied = 0;

        while (next <= tip && applied < maxBlocks && !ct.IsCancellationRequested)
        {
            var block = await _source.GetBlockAsync(next, ct);
            var txs = new List<(DdParsedTx Tx, long? FeeSats)>();
            var mints = new List<VaultFacts>();
            var redeems = new List<RedeemFacts>();
            // DD outputs created earlier in this block, so a redeem spending one in the same block knows its cents.
            var blockOutputs = new Dictionary<DdOutpointRef, long>();

            foreach (var chainTx in block.Txs)
            {
                if (!Crypto.Transactions.DigiDollarScripts.IsDigiDollarVersion(chainTx.Version)) continue;
                var tx = Transaction.Parse(chainTx.Hex, _network);
                var parsed = DdTxParser.Parse(tx);
                ReadVault(tx, next, blockOutputs, mints, redeems);
                if (parsed is null) continue;
                txs.Add((parsed, chainTx.FeeSats));
                foreach (var o in parsed.Outputs) blockOutputs[new DdOutpointRef(parsed.Txid, o.Vout)] = o.AmountCents;
            }
            _store.ApplyBlock(next, block.Hash, block.Time, txs, new DdVaultChanges(mints, redeems),
                DdOraclePrice.FromBlock(block, _network));
            next++;
            applied++;
        }
        return applied;
    }

    /// <summary>How many blocks back a backfill looks for a price: an oracle price is good for 20 blocks.</summary>
    public const int PriceLookbackBlocks = 20;

    /// <summary>The price history's grid: one sample an hour (240 blocks at 15 s).</summary>
    public const int PriceSampleBlocks = 240;

    /// <summary>How many mint or redeem heights one backfill pass prices.</summary>
    public const int PriceBackfillBatch = 50;

    /// <summary>
    /// Price vaults indexed before prices were recorded: for each mint or redeem height with no price, the newest oracle price
    /// in that block or up to <see cref="PriceLookbackBlocks"/> blocks below it (0 when there is none). Returns how many
    /// heights were priced.
    /// </summary>
    public async Task<int> BackfillPricesAsync(int maxHeights, CancellationToken ct)
    {
        var heights = _store.GetHeightsMissingPrice(maxHeights);
        foreach (var height in heights)
            _store.SetPriceAt(height, await PriceInForceAsync(height, ct));
        _store.SeedPricesFromVaults(); // cheap: one INSERT OR IGNORE over the vaults

        // With the vaults priced, the rest of the pass fills the hourly price history the charts read.
        var left = maxHeights - heights.Count;
        var samples = left > 0 && _store.GetState().LastHeight is { } tip
            ? _store.GetPriceSampleHeightsMissing(PriceSampleBlocks, tip, left) : [];
        foreach (var height in samples)
            _store.RecordPriceSample(height, await PriceInForceAsync(height, ct));
        return heights.Count + samples.Count;
    }

    /// <summary>The newest oracle price at or up to <see cref="PriceLookbackBlocks"/> blocks below a height; null when none.</summary>
    private async Task<long?> PriceInForceAsync(int height, CancellationToken ct)
    {
        for (var h = height; h >= 0 && h > height - PriceLookbackBlocks; h--)
            if (DdOraclePrice.FromBlock(await _source.GetBlockAsync(h, ct), _network) is { } found) return found.MicroUsd;
        return null;
    }

    private void ReadVault(Transaction tx, int height, Dictionary<DdOutpointRef, long> blockOutputs,
        List<VaultFacts> mints, List<RedeemFacts> redeems)
    {
        long? DdCents(OutPoint o)
        {
            var key = new DdOutpointRef(o.Hash.ToString(), (int)o.N);
            if (blockOutputs.TryGetValue(key, out var cents)) return cents;
            return _store.GetOutput(key.Txid, key.Vout)?.AmountCents;
        }

        switch (VaultReader.Read(tx, _ddNetwork, DdCents))
        {
            case ReadResult.Mint { Facts: var m }:
                // Consensus accepts a mint only up to unlock − lock blocks; one mined later can't be real.
                var tier = DigiDollarConsensus.TierByIndex(m.Tier)!;
                if (height > DigiDollarConsensus.LastMintableHeight(m.UnlockHeight, tier))
                {
                    _logger.LogWarning("Skipping mint {Txid} at height {Height}: past its last mintable height.", m.MintTxid, height);
                    return;
                }
                mints.Add(m);
                break;
            case ReadResult.Redeem { Facts: var r }:
                redeems.Add(r);
                break;
            case ReadResult.Invalid { Reason: var reason }:
                _logger.LogDebug("DD transaction {Txid} is not a readable mint or redeem: {Reason}", tx.GetHash(), reason);
                break;
        }
    }

    /// <summary>
    /// If the node's hash at our last indexed height differs from the stored one, walk back to the newest height
    /// where they agree and roll the index back to it.
    /// </summary>
    private async Task HandleReorgAsync(CancellationToken ct)
    {
        var state = _store.GetState();
        if (state.LastHeight is not { } last) return;

        var nodeHash = await _source.GetBlockHashAsync(last, ct);
        if (nodeHash == state.LastHash) return;

        var h = last - 1;
        while (h >= _startHeight)
        {
            var stored = _store.GetBlockHash(h);
            if (stored is null) break; // beyond the retention window: restart from the start height
            if (stored == await _source.GetBlockHashAsync(h, ct))
            {
                _store.RollbackTo(h, stored);
                return;
            }
            h--;
        }
        _store.RollbackTo(_startHeight - 1, null);
    }
}
