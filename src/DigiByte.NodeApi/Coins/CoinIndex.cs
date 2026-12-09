using DigiByte.NodeApi.DigiDollar;
using NBitcoin;

namespace DigiByte.NodeApi.Coins;

/// <summary>An unspent output of a tracked address, as of the index's height.</summary>
public sealed record IndexedCoin(string Txid, int Vout, long Sats, int Height, string ScriptHex);

/// <summary>A <c>scantxoutset</c> answer: the coins of the scripts asked about, and the block the scan read the UTXO set at.</summary>
public sealed record CoinScan(int Height, string? BestBlock, IReadOnlyList<IndexedCoin> Coins);

/// <summary>
/// The confirmed coins of the addresses the wallet asks about, kept current block by block so a request doesn't wait on a
/// full <c>scantxoutset</c> (12–27 s on mainnet: it walks the whole UTXO set).
///
/// An address is tracked from its first request: one scan seeds its coins at the height the scan read, the blocks that came
/// in during the scan are replayed for it, and from then on every block is applied: spent outpoints leave, outputs to a
/// tracked script join. A request first catches the index up to the node's tip, so an answer is as current as a scan.
/// Every applied block keeps an undo record for <see cref="MaxUndo"/> blocks: on a reorg (an applied block's hash no longer
/// on the chain) the index rolls back block by block to where the chains meet and applies the new branch. An address seeded
/// from a block that was rolled back is dropped and scanned again. A reorg deeper than the undo records, a gap too long to
/// replay, or any doubt clears the index: addresses are seeded again on their next request. Nothing is ever served from a
/// chain the node has left, so a spent coin is never offered for a mint. In memory only; addresses unused for <see cref="Forget"/> are dropped.
/// </summary>
public sealed class CoinIndex
{
    /// <summary>A gap longer than this many blocks is not replayed: the index starts over (cheaper than fetching every block).</summary>
    public const int MaxReplay = 500;

    /// <summary>Blocks kept undoable. DigiByte's reorgs are almost always one or two blocks; deeper ones start over.</summary>
    public const int MaxUndo = 100;

    /// <summary>The most addresses tracked at once; past it the least recently asked are dropped.</summary>
    public const int MaxTracked = 200_000;

    public static readonly TimeSpan Forget = TimeSpan.FromDays(7);

    private readonly IDdChainSource _chain;
    private readonly Func<IReadOnlyList<string>, CancellationToken, Task<CoinScan>> _scan;
    private readonly Network[] _networks;
    private readonly Func<DateTimeOffset> _now;
    private readonly ILogger? _logger;
    private readonly SemaphoreSlim _gate = new(1, 1);

    private readonly Dictionary<string, Tracked> _byScript = new(StringComparer.Ordinal);
    private readonly Dictionary<OutPoint, string> _scriptOf = new();
    private readonly Dictionary<int, BlockUndo> _undo = new();
    private int _height = -1;
    private string? _hash;

    private sealed class Tracked(string address, int seededAt)
    {
        public string Address { get; } = address;
        /// <summary>The block the seeding scan read: rolling that block (or an earlier one) back invalidates the seed.</summary>
        public int SeededAt { get; } = seededAt;
        public Dictionary<OutPoint, IndexedCoin> Coins { get; } = new();
        public DateTimeOffset LastAsked { get; set; }
    }

    /// <summary>A coin a block took from (<see cref="Spent"/>) or gave to an address, in the order it happened.</summary>
    private sealed record CoinChange(Tracked Owner, OutPoint Outpoint, IndexedCoin Coin, bool Spent);

    /// <summary>What applying a block changed, to undo it on a reorg; <see cref="PrevHash"/> is the block it was applied on.</summary>
    private sealed record BlockUndo(int Height, string Hash, string? PrevHash, List<CoinChange> Changes);

    /// <summary>Blocks rolled back since the index started (for logs and tests).</summary>
    public int RolledBack { get; private set; }

    /// <param name="scan">Runs <c>scantxoutset</c> over <c>addr(...)</c> descriptors for the addresses given.</param>
    /// <param name="networks">The networks an address may be on (testnet nodes also take regtest addresses).</param>
    public CoinIndex(IDdChainSource chain, Func<IReadOnlyList<string>, CancellationToken, Task<CoinScan>> scan,
        IReadOnlyList<Network> networks, Func<DateTimeOffset>? now = null, ILogger? logger = null)
    {
        _chain = chain;
        _scan = scan;
        _networks = networks.ToArray();
        _now = now ?? (() => DateTimeOffset.UtcNow);
        _logger = logger;
    }

    /// <summary>The block the index is current to; -1 before its first request.</summary>
    public int Height => _height;

    public int TrackedCount => _byScript.Count;

    /// <summary>
    /// The coins of <paramref name="addresses"/> at the node's tip, or null when the index can't answer for all of them (an
    /// address it can't read): the caller then scans as before.
    /// </summary>
    public async Task<CoinAnswer?> GetAsync(IReadOnlyList<string> addresses, CancellationToken ct)
    {
        var scripts = new Dictionary<string, string>(StringComparer.Ordinal); // script → address as asked
        foreach (var a in addresses.Distinct(StringComparer.Ordinal))
        {
            if (ScriptOf(a) is not { } script) return null;
            scripts.TryAdd(script, a);
        }

        List<(string Script, string Address)> missing;
        await _gate.WaitAsync(ct);
        try
        {
            await CatchUpAsync(ct);
            missing = scripts.Where(s => !_byScript.ContainsKey(s.Key)).Select(s => (s.Key, s.Value)).ToList();
        }
        finally { _gate.Release(); }

        var scan = missing.Count > 0 ? await SeedAsync(missing, ct) : null;

        await _gate.WaitAsync(ct);
        try
        {
            await CatchUpAsync(ct);
            var now = _now();
            var coins = new List<(string Address, IndexedCoin Coin)>();
            var height = _height;
            // A scan is only used while the block it read is still on the chain: after a reorg its coins may be gone.
            if (scan is not null && scripts.Keys.Any(s => !_byScript.ContainsKey(s))
                && (scan.BestBlock is null || await _chain.GetBlockHashAsync(scan.Height, ct) != scan.BestBlock))
                return null;
            foreach (var (script, address) in scripts)
            {
                if (_byScript.TryGetValue(script, out var t))
                {
                    t.LastAsked = now;
                    coins.AddRange(t.Coins.Values.Select(c => (address, c)));
                }
                else if (scan is not null)
                {
                    // Not kept (the scan read a block the index hasn't reached, or one too far back to replay): answered from
                    // the scan itself, as before the index, its block checked above; seeded again on its next request.
                    coins.AddRange(scan.Coins.Where(c => c.ScriptHex == script).Select(c => (address, c)));
                    height = Math.Min(height, scan.Height);
                }
                else return null;
            }
            return new CoinAnswer(height, coins);
        }
        finally { _gate.Release(); }
    }

    /// <summary>Apply the blocks since the last pass (the background follower calls this between requests).</summary>
    public async Task FollowAsync(CancellationToken ct)
    {
        await _gate.WaitAsync(ct);
        try
        {
            await CatchUpAsync(ct);
            Sweep();
        }
        finally { _gate.Release(); }
    }

    /// <summary>Scan the addresses not tracked yet and track them from the scan's block on (when it's still on the chain).</summary>
    private async Task<CoinScan> SeedAsync(List<(string Script, string Address)> missing, CancellationToken ct)
    {
        var scan = await _scan(missing.Select(m => m.Address).ToList(), ct);

        await _gate.WaitAsync(ct);
        try
        {
            await CatchUpAsync(ct);
            if (_height < scan.Height) return scan; // the scan read a block the tip read hasn't reached: seed next time
            // The scan read the UTXO set at scan.Height: that block must still be on the chain, or the scan saw a dead branch.
            if (scan.BestBlock is { } best && await _chain.GetBlockHashAsync(scan.Height, ct) != best) return scan;
            if (_height - scan.Height > MaxUndo) return scan;

            var fresh = new Dictionary<string, Tracked>(StringComparer.Ordinal);
            foreach (var (script, address) in missing)
                if (!_byScript.ContainsKey(script)) fresh[script] = new Tracked(address, scan.Height) { LastAsked = _now() };
            if (fresh.Count == 0) return scan;

            var spentBy = new Dictionary<OutPoint, string>();
            foreach (var c in scan.Coins)
            {
                if (!fresh.TryGetValue(c.ScriptHex, out var t)) continue;
                var op = new OutPoint(uint256.Parse(c.Txid), (uint)c.Vout);
                t.Coins[op] = c;
                spentBy[op] = c.ScriptHex;
            }
            // Blocks that arrived while the scan ran: apply them to the new addresses only (the others have them already),
            // adding what they changed to those blocks' undo records.
            for (var h = scan.Height + 1; h <= _height; h++)
                Apply(await _chain.GetBlockAsync(h, ct), fresh, spentBy, _undo.TryGetValue(h, out var u) ? u.Changes : null, _networks[0]);

            foreach (var (script, t) in fresh) _byScript[script] = t;
            foreach (var (op, script) in spentBy) _scriptOf[op] = script;
            return scan;
        }
        finally { _gate.Release(); }
    }

    /// <summary>
    /// Bring the index to the node's tip, block by block: roll back blocks that left the chain first. Starts over on a reorg
    /// deeper than the undo records, a gap too long to replay, or a chain that keeps moving under it.
    /// </summary>
    private async Task CatchUpAsync(CancellationToken ct)
    {
        for (var attempt = 0; attempt < 3; attempt++)
        {
            var tip = await _chain.GetTipHeightAsync(ct);
            if (_height < 0 || _byScript.Count == 0)
            {
                // Nothing tracked: nothing to apply. Stand at the tip.
                Reset(tip, await _chain.GetBlockHashAsync(tip, ct));
                return;
            }
            if (!await RollBackAsync(ct))
            {
                _logger?.LogInformation("Coin index: reorg deeper than {Blocks} blocks at {Height}; starting over", MaxUndo, _height);
                Reset(tip, await _chain.GetBlockHashAsync(tip, ct));
                return;
            }
            if (tip - _height > MaxReplay)
            {
                _logger?.LogInformation("Coin index: {Blocks} blocks behind; starting over", tip - _height);
                Reset(tip, await _chain.GetBlockHashAsync(tip, ct));
                return;
            }

            var moved = false;
            for (var h = _height + 1; h <= tip; h++)
            {
                var block = await _chain.GetBlockAsync(h, ct);
                // A block that doesn't extend what we applied: the chain moved under us. Go round (rolling back) again.
                if (await _chain.GetBlockHashAsync(h - 1, ct) != _hash) { moved = true; break; }
                var undo = new BlockUndo(h, block.Hash, _hash, []);
                Apply(block, _byScript, _scriptOf, undo.Changes, _networks[0]);
                _undo[h] = undo;
                _undo.Remove(h - MaxUndo);
                _height = h;
                _hash = block.Hash;
            }
            if (!moved) return;
        }
        _logger?.LogInformation("Coin index: the chain kept moving during catch-up; starting over");
        var top = await _chain.GetTipHeightAsync(ct);
        Reset(top, await _chain.GetBlockHashAsync(top, ct));
    }

    /// <summary>Undo applied blocks until the last one is on the node's chain; false when the undo records run out.</summary>
    private async Task<bool> RollBackAsync(CancellationToken ct)
    {
        var from = _height;
        while (await _chain.GetBlockHashAsync(_height, ct) != _hash)
        {
            if (!_undo.Remove(_height, out var undo) || undo.Hash != _hash) return false;
            Undo(undo);
            _height--;
            _hash = undo.PrevHash;
            RolledBack++;
        }
        if (_height != from) _logger?.LogInformation("Coin index: rolled back {Blocks} block(s) to {Height}", from - _height, _height);
        return true;
    }

    /// <summary>Reverse a block's changes, last first; drop addresses seeded from this block or a later one.</summary>
    private void Undo(BlockUndo undo)
    {
        for (var i = undo.Changes.Count - 1; i >= 0; i--)
        {
            var (owner, op, coin, spent) = undo.Changes[i];
            var current = _byScript.TryGetValue(coin.ScriptHex, out var t) && ReferenceEquals(t, owner);
            if (spent)
            {
                owner.Coins[op] = coin;
                if (current) _scriptOf[op] = coin.ScriptHex;
            }
            else
            {
                owner.Coins.Remove(op);
                if (current) _scriptOf.Remove(op);
            }
        }
        foreach (var script in _byScript.Where(kv => kv.Value.SeededAt >= undo.Height).Select(kv => kv.Key).ToList())
            Drop(script);
    }

    private void Drop(string script)
    {
        if (!_byScript.Remove(script, out var t)) return;
        foreach (var op in t.Coins.Keys) _scriptOf.Remove(op);
    }

    private void Reset(int height, string? hash)
    {
        _byScript.Clear();
        _scriptOf.Clear();
        _undo.Clear();
        _height = height;
        _hash = hash;
    }

    /// <summary>One block, in order: a tx's inputs spend (an earlier output in the same block included), then its outputs join.</summary>
    private static void Apply(ChainBlock block, Dictionary<string, Tracked> tracked, Dictionary<OutPoint, string> scriptOf,
        List<CoinChange>? changes, Network network)
    {
        foreach (var ctx in block.Txs)
        {
            var tx = Transaction.Parse(ctx.Hex, network);
            if (!tx.IsCoinBase)
            {
                foreach (var input in tx.Inputs)
                {
                    if (!scriptOf.Remove(input.PrevOut, out var script)) continue;
                    if (tracked.TryGetValue(script, out var t) && t.Coins.Remove(input.PrevOut, out var coin))
                        changes?.Add(new CoinChange(t, input.PrevOut, coin, Spent: true));
                }
            }
            var txid = tx.GetHash();
            for (var i = 0; i < tx.Outputs.Count; i++)
            {
                var script = tx.Outputs[i].ScriptPubKey.ToHex();
                if (!tracked.TryGetValue(script, out var t)) continue;
                var op = new OutPoint(txid, (uint)i);
                var added = new IndexedCoin(txid.ToString(), i, tx.Outputs[i].Value.Satoshi, block.Height, script);
                t.Coins[op] = added;
                scriptOf[op] = script;
                changes?.Add(new CoinChange(t, op, added, Spent: false));
            }
        }
    }

    /// <summary>Drop addresses not asked about for <see cref="Forget"/>, and the oldest past <see cref="MaxTracked"/>.</summary>
    private void Sweep()
    {
        var now = _now();
        var drop = _byScript.Where(kv => now - kv.Value.LastAsked > Forget).Select(kv => kv.Key).ToList();
        if (_byScript.Count - drop.Count > MaxTracked)
            drop.AddRange(_byScript.Where(kv => now - kv.Value.LastAsked <= Forget)
                .OrderBy(kv => kv.Value.LastAsked).Take(_byScript.Count - drop.Count - MaxTracked).Select(kv => kv.Key));
        foreach (var script in drop) Drop(script);
    }

    private string? ScriptOf(string address)
    {
        foreach (var n in _networks)
        {
            try { return BitcoinAddress.Create(address, n).ScriptPubKey.ToHex(); }
            catch (FormatException) { }
            catch (ArgumentException) { }
        }
        return null;
    }
}

/// <summary>The coins asked about, each with the address it was asked for, as of <see cref="Height"/>.</summary>
public sealed record CoinAnswer(int Height, IReadOnlyList<(string Address, IndexedCoin Coin)> Coins);
