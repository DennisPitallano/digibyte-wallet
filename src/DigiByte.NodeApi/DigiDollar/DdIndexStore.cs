using DigiByte.Crypto.DigiDollar.Models;
using Microsoft.Data.Sqlite;

namespace DigiByte.NodeApi.DigiDollar;

/// <summary>
/// A vault row (spec 015, data-model.md "Table dd_vault"). Keys are 32-byte x-only owner keys. The prices are the oracle
/// DGB/USD price at the mint and redeem blocks in micro-USD (null: not read yet; 0: the block had none); the times are
/// those blocks' times (unix seconds).
/// </summary>
/// <summary>The vaults at one height (<see cref="DdIndexStore.GetHistory"/>).</summary>
public sealed record DdHistoryPoint(int Height, int Count, long PrincipalCents, long CollateralSats,
    int MintedCount, long MintedCents, int RedeemedCount, long RedeemedCents, long? PriceMicroUsd);

public sealed record DdVaultRow(
    string MintTxid,
    int CollateralVout,
    byte[] OwnerKey,
    long PrincipalCents,
    long CollateralSats,
    int Tier,
    int UnlockHeight,
    int MintHeight,
    string? RedeemTxid,
    int? RedeemHeight,
    long? DdBurnedCents,
    long? DdChangeCents,
    long? MintPriceMicroUsd = null,
    long? RedeemPriceMicroUsd = null,
    long? MintTime = null,
    long? RedeemTime = null);

/// <summary>The vault changes one block makes: mints read by <c>VaultReader</c>, and redeems that close a vault.</summary>
public sealed record DdVaultChanges(IReadOnlyList<VaultFacts> Mints, IReadOnlyList<RedeemFacts> Redeems)
{
    public static readonly DdVaultChanges None = new([], []);
}

/// <summary>A DD output row as stored in the index.</summary>
public sealed record DdOutputRow(
    string Txid,
    int Vout,
    byte[] OutputKey,
    long AmountCents,
    string ScriptPubKeyHex,
    long ValueSats,
    int BlockHeight,
    string? SpentByTxid,
    int? SpentHeight);

/// <summary>A DD transaction row as stored in the index.</summary>
/// <summary>
/// A vault's state as the index sees it at a tip (spec 015, research R14). <see cref="DdIndexStore.VaultState"/> and
/// <see cref="DdIndexStore.VaultStateSql"/> are the one definition; every vault read uses them.
/// </summary>
public enum DdVaultState { Open, Unlockable, Redeemed }

/// <summary>The vault list's order: newest mint first, largest DigiDollar first, or soonest unlock first.</summary>
public enum DdVaultSort { Newest, Largest, Unlocking }

/// <summary>How many vaults are in one state, with their principal and collateral.</summary>
public sealed record DdVaultStateTotal(DdVaultState State, int Count, long PrincipalCents, long CollateralSats, long BurnedCents = 0);

/// <summary>A DigiDollar output a redeem spent or made: its outpoint, amount and the block it was created in.</summary>
public sealed record DdFlowOutput(string Txid, int Vout, long AmountCents, int BlockHeight);

/// <summary>What a redeem did with DigiDollar: the outputs it spent (and so burned, less the change) and the change it made.</summary>
public sealed record DdRedeemFlows(IReadOnlyList<DdFlowOutput> Spent, IReadOnlyList<DdFlowOutput> Change);

public sealed record DdTxRow(string Txid, int BlockHeight, long BlockTime, int TxType, long? FeeSats, int Seq);

public sealed record DdIndexerState(int? LastHeight, string? LastHash);

/// <summary>
/// SQLite store for the DigiDollar output index (data-model.md, server side): public chain data only, with no
/// user identifiers. Confirmed blocks only; the mempool is an in-memory overlay.
/// </summary>
public sealed class DdIndexStore : IDisposable
{
    /// <summary>How many recent block hashes are kept for reorg detection.</summary>
    public const int BlockRetention = 500;

    /// <summary>
    /// Bumped whenever the parser starts reading blocks differently, so an index built by an older parser is cleared
    /// and rebuilt from the start height. 2: redeems with no DigiDollar change (no OP_RETURN) are indexed.
    /// 3: vaults (spec 015, <c>dd_vault</c>).
    /// </summary>
    public const int IndexVersion = 3;

    private const string VaultColumns =
        "mint_txid, collateral_vout, owner_key, principal_cents, collateral_sats, tier, unlock_height, mint_height, " +
        "redeem_txid, redeem_height, dd_burned_cents, dd_change_cents";

    // The columns a vault read returns: the stored ones, then the block times of the mint and the redeem.
    private const string VaultSelectColumns = VaultColumns + ", mint_price_micro_usd, redeem_price_micro_usd, " +
        "(SELECT block_time FROM dd_tx WHERE dd_tx.txid = dd_vault.mint_txid) AS mint_time, " +
        "(SELECT block_time FROM dd_tx WHERE dd_tx.txid = dd_vault.redeem_txid) AS redeem_time";

    // The oracle price in force at block $h: the newest one recorded at or below it.
    private const string PriceAtSql = "(SELECT micro_usd FROM dd_price WHERE height <= $h ORDER BY height DESC LIMIT 1)";

    private const string OutputColumns =
        "txid, vout, output_key, amount_cents, script_pubkey, value_sats, block_height, spent_by_txid, spent_height";

    private readonly SqliteConnection _db;
    private readonly object _gate = new();

    public DdIndexStore(string connectionString)
    {
        _db = new SqliteConnection(connectionString);
        _db.Open();
        Exec("""
            PRAGMA journal_mode = WAL;
            CREATE TABLE IF NOT EXISTS dd_output (
              txid TEXT NOT NULL, vout INTEGER NOT NULL, output_key BLOB NOT NULL, amount_cents INTEGER NOT NULL,
              script_pubkey TEXT NOT NULL, value_sats INTEGER NOT NULL DEFAULT 0, block_height INTEGER NOT NULL,
              spent_by_txid TEXT NULL, spent_height INTEGER NULL,
              PRIMARY KEY (txid, vout));
            CREATE INDEX IF NOT EXISTS ix_dd_output_key ON dd_output(output_key);
            CREATE INDEX IF NOT EXISTS ix_dd_output_spent ON dd_output(spent_by_txid);
            CREATE TABLE IF NOT EXISTS dd_tx (
              txid TEXT PRIMARY KEY, block_height INTEGER NOT NULL, block_time INTEGER NOT NULL,
              tx_type INTEGER NOT NULL, fee_sats INTEGER NULL, seq INTEGER NOT NULL);
            CREATE INDEX IF NOT EXISTS ix_dd_tx_height ON dd_tx(block_height, seq);
            CREATE TABLE IF NOT EXISTS dd_block (height INTEGER PRIMARY KEY, hash TEXT NOT NULL);
            CREATE TABLE IF NOT EXISTS indexer_state (
              id INTEGER PRIMARY KEY CHECK (id = 1), last_height INTEGER NULL, last_hash TEXT NULL);
            INSERT OR IGNORE INTO indexer_state (id, last_height, last_hash) VALUES (1, NULL, NULL);
            CREATE TABLE IF NOT EXISTS dd_vault (
              mint_txid TEXT NOT NULL, collateral_vout INTEGER NOT NULL, owner_key BLOB NOT NULL,
              principal_cents INTEGER NOT NULL, collateral_sats INTEGER NOT NULL, tier INTEGER NOT NULL,
              unlock_height INTEGER NOT NULL, mint_height INTEGER NOT NULL,
              redeem_txid TEXT NULL, redeem_height INTEGER NULL, dd_burned_cents INTEGER NULL, dd_change_cents INTEGER NULL,
              PRIMARY KEY (mint_txid, collateral_vout));
            CREATE INDEX IF NOT EXISTS ix_dd_vault_owner ON dd_vault(owner_key);
            CREATE INDEX IF NOT EXISTS ix_dd_vault_mint ON dd_vault(mint_height);
            CREATE TABLE IF NOT EXISTS dd_price (height INTEGER PRIMARY KEY, micro_usd INTEGER NOT NULL);
            CREATE TABLE IF NOT EXISTS dd_price_gap (height INTEGER PRIMARY KEY);
            """);
        AddColumnIfMissing("dd_vault", "mint_price_micro_usd", "INTEGER NULL");
        AddColumnIfMissing("dd_vault", "redeem_price_micro_usd", "INTEGER NULL");
        ResetIfOlderVersion();
    }

    /// <summary>Add a column an older index lacks; its rows get NULL, which the price backfill fills in.</summary>
    private void AddColumnIfMissing(string table, string column, string type)
    {
        using var cmd = _db.CreateCommand();
        cmd.CommandText = $"SELECT COUNT(*) FROM pragma_table_info('{table}') WHERE name = $c";
        cmd.Parameters.AddWithValue("$c", column);
        if (Convert.ToInt32(cmd.ExecuteScalar()) == 0) Exec($"ALTER TABLE {table} ADD COLUMN {column} {type}");
    }

    /// <summary>Clear an index built by an older parser so the indexer rebuilds it, then record the current version.</summary>
    private void ResetIfOlderVersion()
    {
        using var get = _db.CreateCommand();
        get.CommandText = "PRAGMA user_version";
        if (Convert.ToInt32(get.ExecuteScalar()) >= IndexVersion) return;

        using var tx = _db.BeginTransaction();
        Exec("""
            DELETE FROM dd_output;
            DELETE FROM dd_tx;
            DELETE FROM dd_block;
            DELETE FROM dd_vault;
            DELETE FROM dd_price;
            DELETE FROM dd_price_gap;
            UPDATE indexer_state SET last_height = NULL, last_hash = NULL WHERE id = 1;
            """, tx);
        Exec($"PRAGMA user_version = {IndexVersion}", tx);
        tx.Commit();
    }

    public static DdIndexStore InMemory() => new("Data Source=:memory:");

    // ------------------------------------------------------------------ state

    public DdIndexerState GetState()
    {
        lock (_gate)
        {
            using var cmd = _db.CreateCommand();
            cmd.CommandText = "SELECT last_height, last_hash FROM indexer_state WHERE id = 1";
            using var r = cmd.ExecuteReader();
            r.Read();
            return new DdIndexerState(r.IsDBNull(0) ? null : r.GetInt32(0), r.IsDBNull(1) ? null : r.GetString(1));
        }
    }

    public string? GetBlockHash(int height)
    {
        lock (_gate)
        {
            using var cmd = _db.CreateCommand();
            cmd.CommandText = "SELECT hash FROM dd_block WHERE height = $h";
            cmd.Parameters.AddWithValue("$h", height);
            return cmd.ExecuteScalar() as string;
        }
    }

    // ------------------------------------------------------------------ writes

    /// <summary>
    /// Apply one block atomically: insert DD outputs, mark spends (transactions are processed in block order so a
    /// later tx can spend an earlier tx's output in the same block), record the tx rows, and advance the state. The
    /// block's oracle <paramref name="price"/>, when it carries one, is recorded first, so its vaults take it.
    /// </summary>
    public void ApplyBlock(int height, string hash, long blockTime, IReadOnlyList<(DdParsedTx Tx, long? FeeSats)> txs,
        DdVaultChanges? vaults = null, DdBlockPrice? price = null)
    {
        lock (_gate)
        {
            using var tx = _db.BeginTransaction();
            if (price is not null) RecordPrice(height, price.MicroUsd, tx);
            ApplyVaults(height, vaults ?? DdVaultChanges.None, tx);
            var seq = 0;
            foreach (var (parsed, fee) in txs)
            {
                foreach (var o in parsed.Outputs)
                {
                    Exec("""
                        INSERT OR REPLACE INTO dd_output
                        (txid, vout, output_key, amount_cents, script_pubkey, value_sats, block_height, spent_by_txid, spent_height)
                        VALUES ($t, $v, $k, $a, $s, 0, $h, NULL, NULL)
                        """, tx,
                        ("$t", parsed.Txid), ("$v", o.Vout), ("$k", o.OutputKey), ("$a", o.AmountCents),
                        ("$s", o.ScriptPubKeyHex), ("$h", height));
                }

                foreach (var s in parsed.Spends)
                {
                    Exec("""
                        UPDATE dd_output SET spent_by_txid = $by, spent_height = $h
                        WHERE txid = $t AND vout = $v AND spent_by_txid IS NULL
                        """, tx,
                        ("$by", parsed.Txid), ("$h", height), ("$t", s.Txid), ("$v", s.Vout));
                }

                Exec("""
                    INSERT OR REPLACE INTO dd_tx (txid, block_height, block_time, tx_type, fee_sats, seq)
                    VALUES ($t, $h, $bt, $ty, $f, $q)
                    """, tx,
                    ("$t", parsed.Txid), ("$h", height), ("$bt", blockTime), ("$ty", (int)parsed.Type),
                    ("$f", (object?)fee ?? DBNull.Value), ("$q", seq++));
            }

            Exec("INSERT OR REPLACE INTO dd_block (height, hash) VALUES ($h, $x)", tx, ("$h", height), ("$x", hash));
            Exec("DELETE FROM dd_block WHERE height <= $c", tx, ("$c", height - BlockRetention));
            Exec("UPDATE indexer_state SET last_height = $h, last_hash = $x WHERE id = 1", tx, ("$h", height), ("$x", hash));
            tx.Commit();
        }
    }

    /// <summary>Undo everything above <paramref name="height"/> (reorg): drop later outputs/txs and un-spend later spends.</summary>
    public void RollbackTo(int height, string? hashAtHeight)
    {
        lock (_gate)
        {
            using var tx = _db.BeginTransaction();
            Exec("DELETE FROM dd_output WHERE block_height > $h", tx, ("$h", height));
            Exec("UPDATE dd_output SET spent_by_txid = NULL, spent_height = NULL WHERE spent_height > $h", tx, ("$h", height));
            Exec("DELETE FROM dd_tx WHERE block_height > $h", tx, ("$h", height));
            Exec("DELETE FROM dd_vault WHERE mint_height > $h", tx, ("$h", height));
            Exec("DELETE FROM dd_price WHERE height > $h", tx, ("$h", height));
            Exec("DELETE FROM dd_price_gap WHERE height > $h", tx, ("$h", height));
            Exec("""
                UPDATE dd_vault SET redeem_txid = NULL, redeem_height = NULL, dd_burned_cents = NULL, dd_change_cents = NULL,
                  redeem_price_micro_usd = NULL
                WHERE redeem_height > $h
                """, tx, ("$h", height));
            Exec("DELETE FROM dd_block WHERE height > $h", tx, ("$h", height));
            Exec("UPDATE indexer_state SET last_height = $h, last_hash = $x WHERE id = 1", tx,
                ("$h", height < 0 ? DBNull.Value : height), ("$x", (object?)hashAtHeight ?? DBNull.Value));
            tx.Commit();
        }
    }

    // ------------------------------------------------------------------ reads

    public IReadOnlyList<DdOutputRow> GetOutputsByKeys(IReadOnlyCollection<byte[]> keys, bool unspentOnly)
    {
        var rows = new List<DdOutputRow>();
        foreach (var key in keys)
        {
            rows.AddRange(QueryOutputs(
                $"SELECT {OutputColumns} FROM dd_output WHERE output_key = $k {(unspentOnly ? "AND spent_by_txid IS NULL" : "")}",
                ("$k", key)));
        }
        return rows;
    }

    public IReadOnlyList<DdOutputRow> GetOutputsCreatedBy(string txid) =>
        QueryOutputs($"SELECT {OutputColumns} FROM dd_output WHERE txid = $t ORDER BY vout", ("$t", txid));

    public IReadOnlyList<DdOutputRow> GetOutputsSpentBy(string txid) =>
        QueryOutputs($"SELECT {OutputColumns} FROM dd_output WHERE spent_by_txid = $t ORDER BY txid, vout", ("$t", txid));

    public DdOutputRow? GetOutput(string txid, int vout) =>
        QueryOutputs($"SELECT {OutputColumns} FROM dd_output WHERE txid = $t AND vout = $v", ("$t", txid), ("$v", vout))
            .FirstOrDefault();

    public DdTxRow? GetTx(string txid)
    {
        lock (_gate)
        {
            using var cmd = _db.CreateCommand();
            cmd.CommandText = "SELECT txid, block_height, block_time, tx_type, fee_sats, seq FROM dd_tx WHERE txid = $t";
            cmd.Parameters.AddWithValue("$t", txid);
            using var r = cmd.ExecuteReader();
            return r.Read() ? ReadTx(r) : null;
        }
    }

    /// <summary>
    /// Confirmed DD txs that created or spent an output owned by any of <paramref name="keys"/>, newest first
    /// (height desc, seq desc), strictly before <paramref name="before"/> when given.
    /// </summary>
    public IReadOnlyList<DdTxRow> GetTxsTouching(IReadOnlyCollection<byte[]> keys, int count, DdTxRow? before)
    {
        var all = new Dictionary<string, DdTxRow>();
        lock (_gate)
        {
            foreach (var key in keys)
            {
                using var cmd = _db.CreateCommand();
                cmd.CommandText = """
                    SELECT t.txid, t.block_height, t.block_time, t.tx_type, t.fee_sats, t.seq FROM dd_tx t
                    WHERE t.txid IN (SELECT txid FROM dd_output WHERE output_key = $k
                                     UNION SELECT spent_by_txid FROM dd_output WHERE output_key = $k AND spent_by_txid IS NOT NULL)
                    """;
                cmd.Parameters.AddWithValue("$k", key);
                using var r = cmd.ExecuteReader();
                while (r.Read())
                {
                    var row = ReadTx(r);
                    all[row.Txid] = row;
                }
            }
        }

        IEnumerable<DdTxRow> rows = all.Values.OrderByDescending(t => t.BlockHeight).ThenByDescending(t => t.Seq);
        if (before is not null)
            rows = rows.Where(t => t.BlockHeight < before.BlockHeight || (t.BlockHeight == before.BlockHeight && t.Seq < before.Seq));
        return rows.Take(count).ToList();
    }

    // ------------------------------------------------------------------ vaults (spec 015)

    /// <summary>The block's mints go in first, then its redeems close vaults.</summary>
    private void ApplyVaults(int height, DdVaultChanges changes, SqliteTransaction tx)
    {
        foreach (var m in changes.Mints) InsertVault(m, height, tx);
        foreach (var r in changes.Redeems) MarkVaultRedeemed(r, height, tx);
    }

    private void InsertVault(VaultFacts m, int height, SqliteTransaction tx) =>
        Exec($"""
            INSERT OR REPLACE INTO dd_vault ({VaultColumns})
            VALUES ($t, $v, $k, $p, $c, $tier, $u, $h, NULL, NULL, NULL, NULL);
            UPDATE dd_vault SET mint_price_micro_usd = {PriceAtSql} WHERE mint_txid = $t AND collateral_vout = $v;
            """, tx,
            ("$t", m.MintTxid.ToString()), ("$v", (int)m.CollateralOutpoint.N), ("$k", Convert.FromHexString(m.OwnerKeyHex)),
            ("$p", m.PrincipalCents), ("$c", m.CollateralSats), ("$tier", m.Tier), ("$u", m.UnlockHeight), ("$h", height));

    private void MarkVaultRedeemed(RedeemFacts r, int height, SqliteTransaction tx) =>
        Exec($"""
            UPDATE dd_vault SET redeem_txid = $r, redeem_height = $h, dd_burned_cents = $b, dd_change_cents = $c,
              redeem_price_micro_usd = {PriceAtSql}
            WHERE mint_txid = $t AND collateral_vout = $v AND redeem_txid IS NULL
            """, tx,
            ("$r", r.RedeemTxid.ToString()), ("$h", height), ("$b", (object?)r.DdBurnedCents ?? DBNull.Value),
            ("$c", r.DdChangeCents), ("$t", r.ClosedOutpoint.Hash.ToString()), ("$v", (int)r.ClosedOutpoint.N));

    /// <summary>Every vault of the given owner keys (uses <c>ix_dd_vault_owner</c>).</summary>
    public IReadOnlyList<DdVaultRow> GetVaultsByOwners(IReadOnlyCollection<byte[]> ownerKeys)
    {
        var rows = new List<DdVaultRow>();
        foreach (var key in ownerKeys)
            rows.AddRange(QueryVaults($"SELECT {VaultSelectColumns} FROM dd_vault WHERE owner_key = $k ORDER BY mint_height, mint_txid", ("$k", key)));
        return rows;
    }

    /// <summary>Redeemed once a redeem is mined; otherwise unlockable from the unlock height on, open before it.</summary>
    public static DdVaultState VaultState(DdVaultRow row, int tip) =>
        row.RedeemTxid is not null ? DdVaultState.Redeemed : tip >= row.UnlockHeight ? DdVaultState.Unlockable : DdVaultState.Open;

    /// <summary><see cref="VaultState"/> in SQL, as the enum's number, for a tip bound to <c>$tip</c>.</summary>
    internal static readonly string VaultStateSql =
        $"(CASE WHEN redeem_txid IS NOT NULL THEN {(int)DdVaultState.Redeemed} " +
        $"WHEN unlock_height <= $tip THEN {(int)DdVaultState.Unlockable} ELSE {(int)DdVaultState.Open} END)";

    /// <summary>
    /// One page of every vault at <paramref name="tip"/>, optionally only those in one state and only mints whose txid starts
    /// with <paramref name="txidPrefix"/> (lower-case hex). Newest mint first unless <paramref name="sort"/> says otherwise.
    /// </summary>
    public IReadOnlyList<DdVaultRow> GetVaultsPage(
        int tip, DdVaultState? state, int offset, int limit, DdVaultSort sort = DdVaultSort.Newest, string? txidPrefix = null, int? vout = null,
        int? level = null, int? tier = null) =>
        QueryVaults($"""
            SELECT {VaultSelectColumns} FROM dd_vault
            WHERE {VaultFilterSql}
            ORDER BY {OrderSql(sort)}
            LIMIT $limit OFFSET $offset
            """,
            [.. FilterParams(tip, state, txidPrefix, vout, level, tier), ("$limit", limit), ("$offset", offset)]);

    /// <summary>How many vaults <see cref="GetVaultsPage"/> pages through for the same filters.</summary>
    public int CountVaults(int tip, DdVaultState? state, string? txidPrefix = null, int? vout = null, int? level = null, int? tier = null)
    {
        lock (_gate)
        {
            using var cmd = _db.CreateCommand();
            cmd.CommandText = $"SELECT COUNT(*) FROM dd_vault WHERE {VaultFilterSql}";
            foreach (var (n, v) in FilterParams(tip, state, txidPrefix, vout, level, tier)) cmd.Parameters.AddWithValue(n, v);
            return Convert.ToInt32(cmd.ExecuteScalar());
        }
    }

    // A txid prefix is a range on the primary key: every lower-case hex txid starting with "ab" sorts from "ab" to before "abg".
    private static readonly string VaultFilterSql =
        $"($state IS NULL OR {VaultStateSql} = $state) " +
        "AND ($lo IS NULL OR (mint_txid >= $lo AND mint_txid < $hi)) AND ($vout IS NULL OR collateral_vout = $vout) " +
        $"AND ($level IS NULL OR {LevelSql} = $level) AND ($tier IS NULL OR tier = $tier)";

    /// <summary>The level the wallet and the vaults page give a vault by the DigiDollar it issued (DdVaultText.Tier): 0 bronze to 3 obsidian.</summary>
    internal const string LevelSql =
        "(CASE WHEN principal_cents >= 250000 THEN 3 WHEN principal_cents >= 100000 THEN 2 WHEN principal_cents >= 50000 THEN 1 ELSE 0 END)";

    /// <summary>
    /// Where a vault stands among the vaults <see cref="GetVaultsPage"/> gives for the same filters and order: its place (1 is
    /// the first), how many there are, and the outpoints before and after it. Null when the vault isn't among them.
    /// </summary>
    public (int Place, int Total, DdOutpointRef? Before, DdOutpointRef? After)? GetVaultNeighbours(
        string mintTxid, int collateralVout, int tip, DdVaultState? state, DdVaultSort sort, string? txidPrefix, int? vout, int? level, int? tier)
    {
        lock (_gate)
        {
            using var cmd = _db.CreateCommand();
            cmd.CommandText = $"""
                WITH l AS (
                    SELECT mint_txid, collateral_vout, ROW_NUMBER() OVER w AS place, COUNT(*) OVER () AS total,
                           LAG(mint_txid) OVER w AS b_txid, LAG(collateral_vout) OVER w AS b_vout,
                           LEAD(mint_txid) OVER w AS a_txid, LEAD(collateral_vout) OVER w AS a_vout
                    FROM dd_vault WHERE {VaultFilterSql} WINDOW w AS (ORDER BY {OrderSql(sort)}))
                SELECT place, total, b_txid, b_vout, a_txid, a_vout FROM l WHERE mint_txid = $of AND collateral_vout = $ofVout
                """;
            foreach (var (n, v) in FilterParams(tip, state, txidPrefix, vout, level, tier)) cmd.Parameters.AddWithValue(n, v);
            cmd.Parameters.AddWithValue("$of", mintTxid);
            cmd.Parameters.AddWithValue("$ofVout", collateralVout);
            using var r = cmd.ExecuteReader();
            if (!r.Read()) return null;
            DdOutpointRef? At(int i) => r.IsDBNull(i) ? null : new DdOutpointRef(r.GetString(i), r.GetInt32(i + 1));
            return (r.GetInt32(0), r.GetInt32(1), At(2), At(4));
        }
    }

    private static (string, object)[] FilterParams(int tip, DdVaultState? state, string? txidPrefix, int? vout, int? level, int? tier) =>
    [
        ("$tip", tip), ("$state", state is { } st ? (int)st : DBNull.Value),
        ("$lo", (object?)txidPrefix ?? DBNull.Value), ("$hi", txidPrefix is null ? DBNull.Value : txidPrefix + "g"),
        ("$vout", (object?)vout ?? DBNull.Value), ("$level", (object?)level ?? DBNull.Value), ("$tier", (object?)tier ?? DBNull.Value),
    ];

    private static string OrderSql(DdVaultSort sort) => sort switch
    {
        DdVaultSort.Largest => "principal_cents DESC, mint_height DESC, mint_txid DESC, collateral_vout DESC",
        DdVaultSort.Unlocking => "unlock_height ASC, mint_height ASC, mint_txid ASC, collateral_vout ASC",
        _ => "mint_height DESC, mint_txid DESC, collateral_vout DESC",
    };

    /// <summary>
    /// The vaults still holding DGB (open or unlockable at <paramref name="tip"/>) grouped by <paramref name="groupSql"/>:
    /// key, count, principal, collateral.
    /// </summary>
    public IReadOnlyList<(long Key, int Count, long PrincipalCents, long CollateralSats)> GetOutstandingGroups(int tip, string groupSql)
    {
        var rows = new List<(long, int, long, long)>();
        lock (_gate)
        {
            using var cmd = _db.CreateCommand();
            cmd.CommandText = $"""
                SELECT {groupSql} AS k, COUNT(*), COALESCE(SUM(principal_cents), 0), COALESCE(SUM(collateral_sats), 0)
                FROM dd_vault WHERE redeem_txid IS NULL GROUP BY k
                """;
            cmd.Parameters.AddWithValue("$tip", tip);
            using var r = cmd.ExecuteReader();
            while (r.Read()) rows.Add((r.GetInt64(0), r.GetInt32(1), r.GetInt64(2), r.GetInt64(3)));
        }
        return rows;
    }

    /// <summary>The oracle price in force at each height (the newest recorded at or below it); null before the first.</summary>
    public IReadOnlyList<(int Height, long? MicroUsd)> GetPricesAt(IReadOnlyList<int> heights)
    {
        var points = new List<(int, long?)>(heights.Count);
        lock (_gate)
        {
            using var cmd = _db.CreateCommand();
            cmd.CommandText = $"SELECT {PriceAtSql}";
            var h = cmd.Parameters.Add("$h", SqliteType.Integer);
            foreach (var height in heights)
            {
                h.Value = height;
                var v = cmd.ExecuteScalar();
                points.Add((height, v is long l ? l : null));
            }
        }
        return points;
    }

    /// <summary>
    /// The vaults as they stood at each height: those minted by then and not yet redeemed (count, DigiDollar, DGB), the
    /// oracle price in force, and the vaults minted and redeemed in the <paramref name="span"/> blocks up to it.
    /// </summary>
    public IReadOnlyList<DdHistoryPoint> GetHistory(IReadOnlyList<int> heights, int span)
    {
        var points = new List<DdHistoryPoint>(heights.Count);
        lock (_gate)
        {
            using var cmd = _db.CreateCommand();
            cmd.CommandText = $"""
                SELECT
                  COALESCE(SUM(CASE WHEN mint_height <= $h AND (redeem_height IS NULL OR redeem_height > $h) THEN 1 END), 0),
                  COALESCE(SUM(CASE WHEN mint_height <= $h AND (redeem_height IS NULL OR redeem_height > $h) THEN principal_cents END), 0),
                  COALESCE(SUM(CASE WHEN mint_height <= $h AND (redeem_height IS NULL OR redeem_height > $h) THEN collateral_sats END), 0),
                  COALESCE(SUM(CASE WHEN mint_height > $h - $span AND mint_height <= $h THEN 1 END), 0),
                  COALESCE(SUM(CASE WHEN mint_height > $h - $span AND mint_height <= $h THEN principal_cents END), 0),
                  COALESCE(SUM(CASE WHEN redeem_height > $h - $span AND redeem_height <= $h THEN 1 END), 0),
                  COALESCE(SUM(CASE WHEN redeem_height > $h - $span AND redeem_height <= $h THEN COALESCE(dd_burned_cents, principal_cents) END), 0),
                  {PriceAtSql}
                FROM dd_vault
                """;
            var h = cmd.Parameters.Add("$h", SqliteType.Integer);
            cmd.Parameters.AddWithValue("$span", span);
            foreach (var height in heights)
            {
                h.Value = height;
                using var r = cmd.ExecuteReader();
                r.Read();
                points.Add(new DdHistoryPoint(height, r.GetInt32(0), r.GetInt64(1), r.GetInt64(2), r.GetInt32(3), r.GetInt64(4),
                    r.GetInt32(5), r.GetInt64(6), r.IsDBNull(7) ? null : r.GetInt64(7)));
            }
        }
        return points;
    }

    /// <summary>Count, principal and collateral of every vault per state at <paramref name="tip"/>; every state is listed.</summary>
    public IReadOnlyList<DdVaultStateTotal> GetVaultTotals(int tip)
    {
        var found = new Dictionary<DdVaultState, DdVaultStateTotal>();
        lock (_gate)
        {
            using var cmd = _db.CreateCommand();
            cmd.CommandText = $"""
                SELECT {VaultStateSql} AS st, COUNT(*), COALESCE(SUM(principal_cents), 0), COALESCE(SUM(collateral_sats), 0),
                  COALESCE(SUM(dd_burned_cents), 0)
                FROM dd_vault GROUP BY st
                """;
            cmd.Parameters.AddWithValue("$tip", tip);
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                var st = (DdVaultState)r.GetInt32(0);
                found[st] = new DdVaultStateTotal(st, r.GetInt32(1), r.GetInt64(2), r.GetInt64(3), r.GetInt64(4));
            }
        }
        return Enum.GetValues<DdVaultState>().Select(st => found.GetValueOrDefault(st) ?? new DdVaultStateTotal(st, 0, 0, 0)).ToList();
    }

    /// <summary>The DigiDollar outputs a transaction spent and the ones it made, oldest first.</summary>
    public DdRedeemFlows GetRedeemFlows(string txid)
    {
        List<DdFlowOutput> Read(string where)
        {
            using var cmd = _db.CreateCommand();
            cmd.CommandText = $"SELECT txid, vout, amount_cents, block_height FROM dd_output WHERE {where} ORDER BY block_height, txid, vout";
            cmd.Parameters.AddWithValue("$t", txid);
            using var r = cmd.ExecuteReader();
            var list = new List<DdFlowOutput>();
            while (r.Read()) list.Add(new DdFlowOutput(r.GetString(0), r.GetInt32(1), r.GetInt64(2), r.GetInt32(3)));
            return list;
        }
        lock (_gate) return new DdRedeemFlows(Read("spent_by_txid = $t"), Read("txid = $t"));
    }

    public DdVaultRow? GetVault(string mintTxid, int collateralVout) =>
        QueryVaults($"SELECT {VaultSelectColumns} FROM dd_vault WHERE mint_txid = $t AND collateral_vout = $v",
            ("$t", mintTxid), ("$v", collateralVout)).FirstOrDefault();

    // ------------------------------------------------------------------ oracle prices

    /// <summary>Record the price at <paramref name="height"/> when it differs from the one already in force there.</summary>
    private void RecordPrice(int height, long microUsd, SqliteTransaction tx) =>
        Exec($"""
            INSERT OR REPLACE INTO dd_price (height, micro_usd) SELECT $h, $p
            WHERE {PriceAtSql} IS NOT $p
            """, tx, ("$h", height), ("$p", microUsd));

    /// <summary>The newest recorded oracle price and the height it was recorded at; null before any.</summary>
    public (int Height, long MicroUsd)? GetLatestPrice()
    {
        lock (_gate)
        {
            using var cmd = _db.CreateCommand();
            cmd.CommandText = "SELECT height, micro_usd FROM dd_price ORDER BY height DESC LIMIT 1";
            using var r = cmd.ExecuteReader();
            return r.Read() ? (r.GetInt32(0), r.GetInt64(1)) : null;
        }
    }

    /// <summary>Up to <paramref name="limit"/> mint and redeem heights whose vaults have no price read yet, oldest first.</summary>
    /// <summary>
    /// Put the price each vault was minted and redeemed at into the price history: those are the prices in force at those
    /// heights. Rows already there are kept. Returns how many were added.
    /// </summary>
    public int SeedPricesFromVaults()
    {
        lock (_gate)
        {
            using var cmd = _db.CreateCommand();
            cmd.CommandText = """
                INSERT OR IGNORE INTO dd_price (height, micro_usd)
                SELECT mint_height, mint_price_micro_usd FROM dd_vault WHERE mint_price_micro_usd > 0
                UNION SELECT redeem_height, redeem_price_micro_usd FROM dd_vault WHERE redeem_price_micro_usd > 0
                """;
            return cmd.ExecuteNonQuery();
        }
    }

    /// <summary>
    /// The heights on a <paramref name="step"/>-block grid, from the first vault's mint to <paramref name="tip"/>, that the
    /// price history has no row for and no search has come up empty at, newest first: the charts' recent days fill first.
    /// </summary>
    public IReadOnlyList<int> GetPriceSampleHeightsMissing(int step, int tip, int limit)
    {
        lock (_gate)
        {
            using var cmd = _db.CreateCommand();
            cmd.CommandText = "SELECT MIN(mint_height) FROM dd_vault";
            if (cmd.ExecuteScalar() is not long first) return [];
            cmd.CommandText = "SELECT height FROM dd_price WHERE height % $s = 0 UNION SELECT height FROM dd_price_gap";
            cmd.Parameters.AddWithValue("$s", step);
            var known = new HashSet<int>();
            using (var r = cmd.ExecuteReader()) while (r.Read()) known.Add(r.GetInt32(0));
            var heights = new List<int>(limit);
            for (var h = tip / step * step; h >= (first + step - 1) / step * step && heights.Count < limit; h -= step)
                if (!known.Contains(h)) heights.Add(h);
            return heights;
        }
    }

    /// <summary>Record the price in force at a sample height, or that none was found there (so it isn't searched again).</summary>
    public void RecordPriceSample(int height, long? microUsd)
    {
        lock (_gate)
        {
            using var cmd = _db.CreateCommand();
            cmd.CommandText = microUsd is > 0
                ? "INSERT OR IGNORE INTO dd_price (height, micro_usd) VALUES ($h, $p)"
                : "INSERT OR IGNORE INTO dd_price_gap (height) VALUES ($h)";
            cmd.Parameters.AddWithValue("$h", height);
            cmd.Parameters.AddWithValue("$p", microUsd ?? 0);
            cmd.ExecuteNonQuery();
        }
    }

    public IReadOnlyList<int> GetHeightsMissingPrice(int limit)
    {
        var heights = new List<int>();
        lock (_gate)
        {
            using var cmd = _db.CreateCommand();
            cmd.CommandText = """
                SELECT h FROM (
                  SELECT mint_height AS h FROM dd_vault WHERE mint_price_micro_usd IS NULL
                  UNION SELECT redeem_height FROM dd_vault WHERE redeem_height IS NOT NULL AND redeem_price_micro_usd IS NULL)
                ORDER BY h LIMIT $n
                """;
            cmd.Parameters.AddWithValue("$n", limit);
            using var r = cmd.ExecuteReader();
            while (r.Read()) heights.Add(r.GetInt32(0));
        }
        return heights;
    }

    /// <summary>
    /// Give the vaults minted or redeemed at <paramref name="height"/> that have no price yet the price found at or just below
    /// it (backfill), or 0 when none was found, so they are not looked up again.
    /// </summary>
    public void SetPriceAt(int height, long? microUsd)
    {
        lock (_gate)
        {
            using var tx = _db.BeginTransaction();
            var p = microUsd ?? 0;
            Exec("UPDATE dd_vault SET mint_price_micro_usd = $p WHERE mint_height = $h AND mint_price_micro_usd IS NULL", tx,
                ("$p", p), ("$h", height));
            Exec("UPDATE dd_vault SET redeem_price_micro_usd = $p WHERE redeem_height = $h AND redeem_price_micro_usd IS NULL", tx,
                ("$p", p), ("$h", height));
            tx.Commit();
        }
    }

    /// <summary>The query plan of an owner lookup, so a test can check it uses the index.</summary>
    public string ExplainOwnerLookup()
    {
        lock (_gate)
        {
            using var cmd = _db.CreateCommand();
            cmd.CommandText = $"EXPLAIN QUERY PLAN SELECT {VaultColumns} FROM dd_vault WHERE owner_key = $k";
            cmd.Parameters.AddWithValue("$k", new byte[32]);
            using var r = cmd.ExecuteReader();
            var plan = new List<string>();
            while (r.Read()) plan.Add(r.GetString(r.FieldCount - 1));
            return string.Join(" | ", plan);
        }
    }

    private IReadOnlyList<DdVaultRow> QueryVaults(string sql, params (string Name, object Value)[] p)
    {
        var rows = new List<DdVaultRow>();
        lock (_gate)
        {
            using var cmd = _db.CreateCommand();
            cmd.CommandText = sql;
            foreach (var (n, v) in p) cmd.Parameters.AddWithValue(n, v);
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                rows.Add(new DdVaultRow(
                    r.GetString(0), r.GetInt32(1), (byte[])r["owner_key"], r.GetInt64(3), r.GetInt64(4), r.GetInt32(5),
                    r.GetInt32(6), r.GetInt32(7), r.IsDBNull(8) ? null : r.GetString(8), r.IsDBNull(9) ? null : r.GetInt32(9),
                    r.IsDBNull(10) ? null : r.GetInt64(10), r.IsDBNull(11) ? null : r.GetInt64(11),
                    r.IsDBNull(12) ? null : r.GetInt64(12), r.IsDBNull(13) ? null : r.GetInt64(13),
                    r.IsDBNull(14) ? null : r.GetInt64(14), r.IsDBNull(15) ? null : r.GetInt64(15)));
            }
        }
        return rows;
    }

    // ------------------------------------------------------------------ helpers

    private IReadOnlyList<DdOutputRow> QueryOutputs(string sql, params (string Name, object Value)[] p)
    {
        var rows = new List<DdOutputRow>();
        lock (_gate)
        {
            using var cmd = _db.CreateCommand();
            cmd.CommandText = sql;
            foreach (var (n, v) in p) cmd.Parameters.AddWithValue(n, v);
            using var r = cmd.ExecuteReader();
            while (r.Read())
            {
                rows.Add(new DdOutputRow(
                    r.GetString(0), r.GetInt32(1), (byte[])r["output_key"], r.GetInt64(3), r.GetString(4), r.GetInt64(5),
                    r.GetInt32(6), r.IsDBNull(7) ? null : r.GetString(7), r.IsDBNull(8) ? null : r.GetInt32(8)));
            }
        }
        return rows;
    }

    private static DdTxRow ReadTx(SqliteDataReader r) => new(
        r.GetString(0), r.GetInt32(1), r.GetInt64(2), r.GetInt32(3), r.IsDBNull(4) ? null : r.GetInt64(4), r.GetInt32(5));

    private void Exec(string sql, SqliteTransaction? tx = null, params (string Name, object Value)[] p)
    {
        using var cmd = _db.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = sql;
        foreach (var (n, v) in p) cmd.Parameters.AddWithValue(n, v);
        cmd.ExecuteNonQuery();
    }

    public void Dispose() => _db.Dispose();
}
