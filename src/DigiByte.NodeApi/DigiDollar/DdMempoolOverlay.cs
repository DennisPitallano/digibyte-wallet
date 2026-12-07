using DigiByte.Crypto.DigiDollar;
using DigiByte.Crypto.DigiDollar.Models;
using DigiByte.Crypto.Transactions;
using NBitcoin;

namespace DigiByte.NodeApi.DigiDollar;

/// <summary>
/// In-memory view of unconfirmed DigiDollar transactions (never persisted). Refreshed from the node mempool on a
/// timer; transactions that left the mempool (mined or dropped) disappear on the next refresh.
/// Spec 015 adds the vault side (data-model.md "Mempool overlay additions"): <see cref="PendingMints"/>,
/// <see cref="PendingRedeems"/>, and <see cref="SeenMints"/>, which outlive the mempool until 100 blocks after the
/// mint could last have been mined, so an unmined mint can be shown as expired.
/// </summary>
public sealed class DdMempoolOverlay
{
    /// <summary>How long a seen mint is remembered after its last mintable height.</summary>
    public const int SeenMintRetentionBlocks = 100;

    private readonly Network _network;
    private readonly DigiDollarNetwork _ddNetwork;
    private readonly object _gate = new();
    private Dictionary<string, DdParsedTx> _txs = new();
    private Dictionary<string, ReadResult> _vaults = new();
    private readonly Dictionary<string, VaultFacts> _seen = new();
    private readonly HashSet<string> _notDd = new();

    public DdMempoolOverlay(Network network)
    {
        _network = network;
        _ddNetwork = DigiDollarConsensus.For(network);
    }

    public async Task RefreshAsync(IDdChainSource source, CancellationToken ct)
    {
        var txids = await source.GetMempoolTxidsAsync(ct);
        var current = new HashSet<string>(txids);

        Dictionary<string, DdParsedTx> existing;
        Dictionary<string, ReadResult> existingVaults;
        lock (_gate)
        {
            existing = _txs;
            existingVaults = _vaults;
            _notDd.IntersectWith(current); // forget non-DD txids that left the mempool
        }

        var next = new Dictionary<string, DdParsedTx>();
        var nextVaults = new Dictionary<string, ReadResult>();
        foreach (var txid in txids)
        {
            var knownTx = existing.TryGetValue(txid, out var known);
            var knownVault = existingVaults.TryGetValue(txid, out var vault);
            if (knownTx || knownVault)
            {
                if (knownTx) next[txid] = known!;
                if (knownVault) nextVaults[txid] = vault!;
                continue;
            }
            lock (_gate) { if (_notDd.Contains(txid)) continue; }

            var hex = await source.GetRawTransactionHexAsync(txid, ct);
            if (hex is null) continue; // raced with a block

            var tx = Transaction.Parse(hex, _network);
            var isDd = DigiDollarScripts.IsDigiDollarVersion(tx.Version);
            var parsed = isDd ? DdTxParser.Parse(tx) : null;
            var read = isDd ? VaultReader.Read(tx, _ddNetwork) : null;
            var isVault = read is ReadResult.Mint or ReadResult.Redeem;
            if (parsed is null && !isVault)
            {
                lock (_gate) { _notDd.Add(txid); }
                continue;
            }
            if (parsed is not null) next[txid] = parsed;
            if (isVault) nextVaults[txid] = read!;
        }

        var tip = await source.GetTipHeightAsync(ct);
        lock (_gate)
        {
            _txs = next;
            _vaults = nextVaults;
            RememberMints(nextVaults.Values);
            PruneSeenMints(tip);
        }
    }

    public IReadOnlyCollection<DdParsedTx> Transactions
    {
        get { lock (_gate) { return _txs.Values.ToList(); } }
    }

    public DdParsedTx? Get(string txid)
    {
        lock (_gate) { return _txs.GetValueOrDefault(txid); }
    }

    /// <summary>Outpoints spent by mempool transactions, mapped to the spending txid.</summary>
    public IReadOnlyDictionary<DdOutpointRef, string> SpentOutpoints()
    {
        var map = new Dictionary<DdOutpointRef, string>();
        lock (_gate)
        {
            foreach (var tx in _txs.Values)
                foreach (var s in tx.Spends)
                    map[s] = tx.Txid;
        }
        return map;
    }

    /// <summary>Mints in the mempool, keyed by lowercase owner key hex.</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<VaultFacts>> PendingMints
    {
        get
        {
            lock (_gate)
            {
                return _vaults.Values.OfType<ReadResult.Mint>().Select(m => m.Facts)
                    .GroupBy(f => f.OwnerKeyHex)
                    .ToDictionary(g => g.Key, g => (IReadOnlyList<VaultFacts>)g.ToList());
            }
        }
    }

    /// <summary>Redeems in the mempool, keyed by the collateral outpoint they spend, mapped to the redeem txid.</summary>
    public IReadOnlyDictionary<DdOutpointRef, string> PendingRedeems
    {
        get
        {
            lock (_gate)
            {
                var map = new Dictionary<DdOutpointRef, string>();
                foreach (var r in _vaults.Values.OfType<ReadResult.Redeem>().Select(r => r.Facts))
                    map[new DdOutpointRef(r.ClosedOutpoint.Hash.ToString(), (int)r.ClosedOutpoint.N)] = r.RedeemTxid.ToString();
                return map;
            }
        }
    }

    /// <summary>Mints seen in the mempool since the last restart (mined or not), until their retention ends.</summary>
    public IReadOnlyCollection<VaultFacts> SeenMints
    {
        get { lock (_gate) { return _seen.Values.ToList(); } }
    }

    /// <summary>Test seam and indexer hook: replace the overlay contents directly.</summary>
    public void Set(IEnumerable<DdParsedTx> txs)
    {
        lock (_gate) { _txs = txs.ToDictionary(t => t.Txid); }
    }

    /// <summary>Test seam: replace the mempool mints and redeems directly. Mints are also remembered as seen.</summary>
    public void SetVaults(IEnumerable<VaultFacts> mints, IEnumerable<RedeemFacts> redeems)
    {
        var map = new Dictionary<string, ReadResult>();
        foreach (var m in mints) map[m.MintTxid.ToString()] = new ReadResult.Mint(m);
        foreach (var r in redeems) map[r.RedeemTxid.ToString()] = new ReadResult.Redeem(r);
        lock (_gate)
        {
            _vaults = map;
            RememberMints(map.Values);
        }
    }

    /// <summary>Forgets seen mints whose last mintable height is more than <see cref="SeenMintRetentionBlocks"/> behind <paramref name="tip"/>.</summary>
    public void PruneSeenMints(int tip)
    {
        lock (_gate)
        {
            foreach (var (txid, m) in _seen.ToList())
            {
                var tier = DigiDollarConsensus.TierByIndex(m.Tier);
                if (tier is null || tip > DigiDollarConsensus.LastMintableHeight(m.UnlockHeight, tier) + SeenMintRetentionBlocks)
                    _seen.Remove(txid);
            }
        }
    }

    private void RememberMints(IEnumerable<ReadResult> reads)
    {
        foreach (var m in reads.OfType<ReadResult.Mint>())
            _seen[m.Facts.MintTxid.ToString()] = m.Facts;
    }
}
