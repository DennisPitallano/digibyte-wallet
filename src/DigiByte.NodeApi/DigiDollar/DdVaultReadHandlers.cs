using System.Text.RegularExpressions;
using DigiByte.Crypto.DigiDollar;
using DigiByte.Crypto.DigiDollar.Models;
using DigiByte.NodeApi.RpcClient;
using Microsoft.AspNetCore.Mvc;

namespace DigiByte.NodeApi.DigiDollar;

public sealed record DdVaultsByOwnerRequest(string[]? OwnerKeys);

/// <summary>
/// Spec 015 vault reads (contracts/vaults-by-owner.md, contracts/vault-redeem-needs.md). Owner keys come only in a POST
/// body, never in a URL. States are computed at read time from the index, the mempool overlay and the tip (research R14).
/// The node API holds no health-to-ratio table: the burn uses the node's own <c>err_ratio_bps</c> (research R10).
/// </summary>
public static partial class DdVaultReadHandlers
{
    public const int MaxOwnerKeys = 200;

    /// <summary>The vault list's page size when none is asked for, and the most it gives in one page.</summary>
    public const int DefaultListPageSize = 25;
    public const int MaxListPageSize = 100;

    /// <summary>Headers more than this many blocks ahead of the tip count as "node not synced".</summary>
    public const int MaxHeaderLagBlocks = 6;

    [GeneratedRegex("^[0-9a-fA-F]{64}$")]
    private static partial Regex HexPattern();

    private static IResult Disabled() => Results.Json(new { error = "digidollar_disabled" }, statusCode: 503);

    private static IResult Error(int status, string code, object? extra = null) =>
        Results.Json(extra is null ? new { error = code } : new { error = code, detail = extra }, statusCode: status);

    /// <summary>The 503 answers shared by both reads, or null when the index can answer.</summary>
    private static IResult? NotReady(DdIndexStatus status)
    {
        if (status.TipHeight is { } tip && status.NetworkHeight is { } net && net - tip > MaxHeaderLagBlocks)
            return Error(503, "node_not_synced");
        var lag = status.LagBlocks;
        if (lag is null || lag > DigiDollarReadHandlers.MaxIndexLagBlocks)
            return Error(503, "indexer_behind", new { lagBlocks = lag });
        return null;
    }

    private static bool ValidKey(string? key) =>
        key is not null && HexPattern().IsMatch(key) && CollateralScript.IsValidXOnly(Convert.FromHexString(key));

    public static IResult ByOwner(
        DdVaultsByOwnerRequest? req, DigiDollarConfig config, [FromServices] DdIndexStore store, [FromServices] DdMempoolOverlay mempool, DdIndexStatus status)
    {
        if (!config.Enabled) return Disabled();
        var keys = req?.OwnerKeys;
        if (keys is null || keys.Length == 0) return Error(400, "invalid_request", "ownerKeys is required");
        if (keys.Length > MaxOwnerKeys) return Error(413, "too_many_keys");

        var bad = keys.Where(k => !ValidKey(k)).Select(k => k ?? "").ToList();
        if (bad.Count > 0) return Error(400, "invalid_owner_key", bad);
        if (NotReady(status) is { } notReady) return notReady;

        // De-duplicated (case-insensitive), order kept; each key is answered as it was sent.
        var asked = new List<(string AsSent, string Hex)>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var k in keys)
            if (seen.Add(k.ToLowerInvariant())) asked.Add((k, k.ToLowerInvariant()));

        var tip = status.TipHeight!.Value;
        var rows = store.GetVaultsByOwners(asked.Select(a => Convert.FromHexString(a.Hex)).ToList());
        var rowsByOwner = rows.GroupBy(r => Convert.ToHexStringLower(r.OwnerKey)).ToDictionary(g => g.Key, g => g.ToList());
        var indexed = rows.Select(r => (r.MintTxid, r.CollateralVout)).ToHashSet();
        var pendingMints = mempool.PendingMints;
        var pendingRedeems = mempool.PendingRedeems;
        var seenMints = mempool.SeenMints.GroupBy(m => m.OwnerKeyHex).ToDictionary(g => g.Key, g => g.ToList());

        var body = new Dictionary<string, object[]>(StringComparer.Ordinal);
        foreach (var (asSent, hex) in asked)
        {
            var list = new List<object>();
            foreach (var r in rowsByOwner.GetValueOrDefault(hex) ?? [])
            {
                var state = StateWord(DdIndexStore.VaultState(r, tip));
                var pendingRedeem = r.RedeemTxid is not null ? null : pendingRedeems.GetValueOrDefault(new DdOutpointRef(r.MintTxid, r.CollateralVout));
                list.Add(View(r.MintTxid, r.CollateralVout, r.CollateralSats, r.PrincipalCents, r.Tier, r.UnlockHeight, r.MintHeight,
                    state, tip, r.RedeemTxid, r.RedeemHeight, pendingRedeem, r));
            }

            // Unmined mints: in the mempool now (pending, or expired once it can no longer be mined), or seen there
            // earlier and now past their last mintable height (expired).
            var unmined = new Dictionary<string, VaultFacts>(StringComparer.Ordinal);
            foreach (var m in pendingMints.GetValueOrDefault(hex) ?? []) unmined[m.MintTxid.ToString()] = m;
            var inMempool = unmined.Keys.ToHashSet();
            foreach (var m in seenMints.GetValueOrDefault(hex) ?? []) unmined.TryAdd(m.MintTxid.ToString(), m);

            foreach (var m in unmined.Values)
            {
                if (indexed.Contains((m.MintTxid.ToString(), (int)m.CollateralOutpoint.N))) continue;
                var expired = tip >= DigiDollarConsensus.LastMintableHeight(m.UnlockHeight, DigiDollarConsensus.TierByIndex(m.Tier)!);
                if (!expired && !inMempool.Contains(m.MintTxid.ToString())) continue; // dropped from the mempool: nothing to show
                list.Add(View(m.MintTxid.ToString(), (int)m.CollateralOutpoint.N, m.CollateralSats, m.PrincipalCents, m.Tier,
                    m.UnlockHeight, null, expired ? "expired" : "pending", tip, null, null, null));
            }
            body[asSent] = list.ToArray();
        }
        return Results.Json(new { height = tip, vaults = body });
    }

    /// <summary>A state as the vault reads write it.</summary>
    public static string StateWord(DdVaultState state) => state switch
    {
        DdVaultState.Open => "open",
        DdVaultState.Unlockable => "unlockable",
        _ => "redeemed",
    };

    /// <summary>The <c>state</c> filter of the vault list; "locked" and "ready" are the status page's words for open and unlockable.</summary>
    private static bool TryParseState(string? text, out DdVaultState? state)
    {
        (var ok, state) = text?.Trim().ToLowerInvariant() switch
        {
            null or "" or "all" => (true, (DdVaultState?)null),
            "open" or "locked" => (true, DdVaultState.Open),
            "unlockable" or "ready" => (true, DdVaultState.Unlockable),
            "redeemed" => (true, DdVaultState.Redeemed),
            _ => (false, null),
        };
        return ok;
    }

    /// <summary>
    /// Every vault on chain, newest mint first, a page at a time: public outpoints and amounts only, never owner keys (the
    /// list must not let anyone group vaults by owner). Only mined vaults: unmined mints stay with by-owner.
    /// </summary>
    public static IResult List(
        string? state, int? page, int? pageSize, DigiDollarConfig config, [FromServices] DdIndexStore store,
        [FromServices] DdMempoolOverlay mempool, DdIndexStatus status, string? sort = null, string? q = null,
        string? level = null, [FromQuery(Name = "lock")] int? lockTier = null)
    {
        if (!config.Enabled) return Disabled();
        if (!TryParseState(state, out var filter)) return Error(400, "invalid_state", "state is one of open, unlockable, redeemed");
        if (!TryParseSort(sort, out var order)) return Error(400, "invalid_sort", "sort is one of newest, largest, unlocking");
        if (!TryParseQuery(q, out var prefix, out var vout))
            return Error(400, "invalid_query", "q is a mint txid, at least 8 of its first hex digits, or txid:vout");
        if (ParseGroups(level, lockTier, out var levelIndex) is { } badGroup) return badGroup;
        var p = page ?? 1;
        var size = Math.Min(pageSize ?? DefaultListPageSize, MaxListPageSize);
        if (p < 1 || size < 1) return Error(400, "invalid_request", "page and pageSize start at 1");
        if (NotReady(status) is { } notReady) return notReady;

        var tip = status.TipHeight!.Value;
        var totals = store.GetVaultTotals(tip);
        var total = prefix is not null || levelIndex is not null || lockTier is not null ? store.CountVaults(tip, filter, prefix, vout, levelIndex, lockTier)
            : filter is { } f ? totals.Single(t => t.State == f).Count : totals.Sum(t => t.Count);
        var offset = (long)(p - 1) * size;
        var rows = offset >= total ? [] : store.GetVaultsPage(tip, filter, (int)offset, size, order, prefix, vout, levelIndex, lockTier);
        var pendingRedeems = mempool.PendingRedeems;

        return Results.Json(new
        {
            height = tip,
            priceMicroUsd = store.GetLatestPrice()?.MicroUsd,
            state = filter is { } sf ? StateWord(sf) : null,
            sort = SortWord(order),
            q = prefix is null ? null : vout is { } n ? $"{prefix}:{n}" : prefix,
            level = levelIndex is { } li ? LevelNames[li] : null,
            @lock = lockTier,
            page = p,
            pageSize = size,
            total,
            totals = totals.ToDictionary(t => StateWord(t.State), t => new
            {
                count = t.Count,
                principalCents = t.PrincipalCents,
                collateralSats = t.CollateralSats,
                burnedCents = t.State == DdVaultState.Redeemed ? t.BurnedCents : (long?)null,
            }),
            vaults = rows.Select(r => ListItem(r, tip, pendingRedeems)),
        });
    }

    /// <summary>One mined vault, as the list gives it (spec 038 vault page), or 404 <c>vault_not_found</c>.</summary>
    public static IResult One(
        string mintTxid, int collateralVout, DigiDollarConfig config, [FromServices] DdIndexStore store,
        [FromServices] DdMempoolOverlay mempool, DdIndexStatus status)
    {
        if (!config.Enabled) return Disabled();
        if (!HexPattern().IsMatch(mintTxid ?? "") || collateralVout < 0) return Error(400, "invalid_outpoint");
        if (NotReady(status) is { } notReady) return notReady;
        var tip = status.TipHeight!.Value;
        var latest = store.GetLatestPrice();
        return store.GetVault(mintTxid!.ToLowerInvariant(), collateralVout) is { } row
            ? Results.Json(new
            {
                height = tip, priceMicroUsd = latest?.MicroUsd, priceHeight = latest?.Height,
                vault = ListItem(row, tip, mempool.PendingRedeems),
                prices = PriceSeries(store, row.MintHeight, row.RedeemHeight ?? tip),
                repaid = row.RedeemTxid is { } redeem ? Repaid(store.GetRedeemFlows(redeem)) : null,
            })
            : Error(404, "vault_not_found");
    }

    /// <summary>
    /// The vaults before and after one in the list, for the same filters and order as <see cref="List"/>, with its place in it.
    /// <c>place</c> is null when the vault isn't in that list (it may have been redeemed since).
    /// </summary>
    public static IResult Neighbours(
        string mintTxid, int collateralVout, DigiDollarConfig config, [FromServices] DdIndexStore store, DdIndexStatus status,
        string? state = null, string? sort = null, string? q = null, string? level = null, [FromQuery(Name = "lock")] int? lockTier = null)
    {
        if (!config.Enabled) return Disabled();
        if (!HexPattern().IsMatch(mintTxid ?? "") || collateralVout < 0) return Error(400, "invalid_outpoint");
        if (!TryParseState(state, out var filter)) return Error(400, "invalid_state", "state is one of open, unlockable, redeemed");
        if (!TryParseSort(sort, out var order)) return Error(400, "invalid_sort", "sort is one of newest, largest, unlocking");
        if (!TryParseQuery(q, out var prefix, out var vout))
            return Error(400, "invalid_query", "q is a mint txid, at least 8 of its first hex digits, or txid:vout");
        if (ParseGroups(level, lockTier, out var levelIndex) is { } badGroup) return badGroup;
        if (NotReady(status) is { } notReady) return notReady;

        static object? Out(DdOutpointRef? o) => o is { } x ? new { mintTxid = x.Txid, collateralVout = x.Vout } : null;
        var found = store.GetVaultNeighbours(mintTxid!.ToLowerInvariant(), collateralVout, status.TipHeight!.Value, filter, order, prefix, vout, levelIndex, lockTier);
        return Results.Json(new { place = found?.Place, total = found?.Total, before = Out(found?.Before), after = Out(found?.After) });
    }

    /// <summary>Blocks in a day at DigiByte's 15 s target, for the unlock windows.</summary>
    public const int BlocksPerDay = 5_760;

    /// <summary>Weeks of unlocks the summary's schedule covers, from the tip.</summary>
    public const int ScheduleWeeks = 13;

    /// <summary>Days of daily history the summary gives, ending at the tip.</summary>
    public const int HistoryDays = 30;

    /// <summary>The unlock windows the summary counts, in days from the tip.</summary>
    public static readonly int[] UnlockWindowDays = [7, 30, 90];

    // The levels the wallet and the page give a vault by the DigiDollar it issued (DdVaultText.Tier).
    private static readonly string[] LevelNames = ["bronze", "silver", "gold", "obsidian"];

    /// <summary>The <c>level</c> and <c>lock</c> filters: a level's name, and a lock tier's number (0 is the shortest).</summary>
    private static IResult? ParseGroups(string? level, int? lockTier, out int? levelIndex)
    {
        levelIndex = null;
        if (!string.IsNullOrWhiteSpace(level))
        {
            var i = Array.IndexOf(LevelNames, level.Trim().ToLowerInvariant());
            if (i < 0) return Error(400, "invalid_level", "level is one of bronze, silver, gold, obsidian");
            levelIndex = i;
        }
        return lockTier is { } t && DigiDollarConsensus.TierByIndex(t) is null
            ? Error(400, "invalid_lock", $"lock is a lock tier, 0 to {DigiDollarConsensus.AllTiers.Count() - 1}")
            : null;
    }

    /// <summary>
    /// What the vaults still holding DGB add up to (spec 038 vault page): the DigiDollar they issued and the DGB behind it,
    /// split by level and by lock period, and how much unlocks within 7, 30 and 90 days. Aggregates only, no outpoints.
    /// </summary>
    public static IResult Summary(DigiDollarConfig config, [FromServices] DdIndexStore store, DdIndexStatus status)
    {
        if (!config.Enabled) return Disabled();
        if (NotReady(status) is { } notReady) return notReady;
        var tip = status.TipHeight!.Value;

        static object Sum(int count, long cents, long sats) => new { count, principalCents = cents, collateralSats = sats };

        var levels = store.GetOutstandingGroups(tip, DdIndexStore.LevelSql).ToDictionary(g => g.Key);
        var tiers = store.GetOutstandingGroups(tip, "tier").ToDictionary(g => g.Key);

        // Ready now (0), then the first window each still-locked vault falls in (its days), or later (-1).
        var windowSql = "(CASE WHEN unlock_height <= $tip THEN 0 " +
            string.Concat(UnlockWindowDays.Select(d => $"WHEN unlock_height <= $tip + {d * BlocksPerDay} THEN {d} ")) + "ELSE -1 END)";
        var windows = store.GetOutstandingGroups(tip, windowSql).ToDictionary(g => g.Key);
        var outstanding = (Count: 0, Cents: 0L, Sats: 0L);
        foreach (var g in windows.Values) outstanding = (outstanding.Count + g.Count, outstanding.Cents + g.PrincipalCents, outstanding.Sats + g.CollateralSats);

        var unlocking = new List<object>();
        var running = (Count: 0, Cents: 0L, Sats: 0L);
        foreach (var d in UnlockWindowDays)
        {
            if (windows.TryGetValue(d, out var w)) running = (running.Count + w.Count, running.Cents + w.PrincipalCents, running.Sats + w.CollateralSats);
            unlocking.Add(new { days = d, blocks = d * BlocksPerDay, count = running.Count, principalCents = running.Cents, collateralSats = running.Sats });
        }
        var ready = windows.GetValueOrDefault(0);

        // What unlocks in each of the next weeks (not cumulative), for the schedule chart.
        var weekBlocks = 7 * BlocksPerDay;
        var weekSql = $"(CASE WHEN unlock_height <= $tip THEN -1 ELSE (unlock_height - $tip - 1) / {weekBlocks} END)";
        var weeks = store.GetOutstandingGroups(tip, weekSql).ToDictionary(g => g.Key);
        var schedule = Enumerable.Range(0, ScheduleWeeks).Select(w =>
        {
            var g = weeks.GetValueOrDefault(w);
            return new { week = w, fromBlocks = w * weekBlocks, toBlocks = (w + 1) * weekBlocks, count = g.Count, principalCents = g.PrincipalCents, collateralSats = g.CollateralSats };
        });

        // One point a day for the last HistoryDays days, oldest first, ending at the tip.
        var heights = Enumerable.Range(0, HistoryDays + 1).Select(d => tip - (HistoryDays - d) * BlocksPerDay).Where(h => h >= 0).ToList();
        var history = store.GetHistory(heights, BlocksPerDay).Select(p => new
        {
            height = p.Height,
            count = p.Count,
            principalCents = p.PrincipalCents,
            collateralSats = p.CollateralSats,
            priceMicroUsd = p.PriceMicroUsd,
            minted = new { count = p.MintedCount, principalCents = p.MintedCents },
            redeemed = new { count = p.RedeemedCount, principalCents = p.RedeemedCents },
        });

        return Results.Json(new
        {
            height = tip,
            outstanding = Sum(outstanding.Count, outstanding.Cents, outstanding.Sats),
            ready = Sum(ready.Count, ready.PrincipalCents, ready.CollateralSats),
            unlocking,
            schedule,
            history,
            byLevel = LevelNames.Select((name, i) =>
            {
                var g = levels.GetValueOrDefault(i);
                return new { level = name, count = g.Count, principalCents = g.PrincipalCents, collateralSats = g.CollateralSats };
            }),
            byLock = DigiDollarConsensus.AllTiers.Select(t =>
            {
                var g = tiers.GetValueOrDefault(t.Index);
                return new { tier = t.Index, lockBlocks = t.LockBlocks, count = g.Count, principalCents = g.PrincipalCents, collateralSats = g.CollateralSats };
            }),
        });
    }

    /// <summary>
    /// The DigiDollar a redeem spent and the change it made. DigiDollar is interchangeable, so these are the outputs the
    /// redeem spent, not necessarily ones this vault minted.
    /// </summary>
    private static object Repaid(DdRedeemFlows f)
    {
        static object Out(DdFlowOutput o) => new { txid = o.Txid, vout = o.Vout, amountCents = o.AmountCents, height = o.BlockHeight };
        return new
        {
            spentCents = f.Spent.Sum(o => o.AmountCents),
            changeCents = f.Change.Sum(o => o.AmountCents),
            spent = f.Spent.Select(Out),
            change = f.Change.Select(Out),
        };
    }

    /// <summary>Points the single vault's price series has at most, from its mint block to the tip (or its redeem block).</summary>
    public const int PriceSeriesPoints = 60;

    /// <summary>The oracle price at evenly spaced heights from <paramref name="from"/> to <paramref name="to"/>, both included; gaps left out.</summary>
    private static object[] PriceSeries(DdIndexStore store, int from, int to)
    {
        if (to < from) return [];
        var steps = Math.Min(PriceSeriesPoints - 1, to - from);
        var heights = Enumerable.Range(0, steps + 1).Select(i => steps == 0 ? from : from + (int)((long)(to - from) * i / steps)).Distinct().ToList();
        return store.GetPricesAt(heights).Where(p => p.MicroUsd is > 0).Select(p => (object)new { height = p.Height, microUsd = p.MicroUsd }).ToArray();
    }

    private static object ListItem(DdVaultRow r, int tip, IReadOnlyDictionary<DdOutpointRef, string> pendingRedeems)
    {
        var st = DdIndexStore.VaultState(r, tip);
        return new
        {
            mintTxid = r.MintTxid,
            collateralVout = r.CollateralVout,
            principalCents = r.PrincipalCents,
            collateralSats = r.CollateralSats,
            tier = r.Tier,
            lockBlocks = DigiDollarConsensus.TierByIndex(r.Tier)?.LockBlocks,
            lockRatioPercent = DigiDollarConsensus.TierByIndex(r.Tier)?.RatioPercent,
            mintHeight = r.MintHeight,
            mintTime = Time(r.MintTime),
            mintPriceMicroUsd = Price(r.MintPriceMicroUsd),
            unlockHeight = r.UnlockHeight,
            blocksToUnlock = Math.Max(0, r.UnlockHeight - tip),
            state = StateWord(st),
            redeemTxid = r.RedeemTxid,
            redeemHeight = r.RedeemHeight,
            redeemTime = Time(r.RedeemTime),
            redeemPriceMicroUsd = Price(r.RedeemPriceMicroUsd),
            ddBurnedCents = r.RedeemTxid is null ? null : r.DdBurnedCents,
            ddChangeCents = r.RedeemTxid is null ? null : r.DdChangeCents,
            pendingRedeemTxid = st == DdVaultState.Redeemed ? null
                : pendingRedeems.GetValueOrDefault(new DdOutpointRef(r.MintTxid, r.CollateralVout)),
        };
    }

    private static DateTime? Time(long? unix) => unix is { } t ? DateTimeOffset.FromUnixTimeSeconds(t).UtcDateTime : null;

    // 0 means the block had no oracle price; the API says null for both "none" and "not read yet".
    private static long? Price(long? microUsd) => microUsd is > 0 ? microUsd : null;

    private static bool TryParseSort(string? text, out DdVaultSort sort)
    {
        (var ok, sort) = text?.Trim().ToLowerInvariant() switch
        {
            null or "" or "newest" => (true, DdVaultSort.Newest),
            "largest" => (true, DdVaultSort.Largest),
            "unlocking" or "soonest" => (true, DdVaultSort.Unlocking),
            _ => (false, DdVaultSort.Newest),
        };
        return ok;
    }

    private static string SortWord(DdVaultSort sort) => sort switch
    {
        DdVaultSort.Largest => "largest",
        DdVaultSort.Unlocking => "unlocking",
        _ => "newest",
    };

    [GeneratedRegex("^(?<hex>[0-9a-f]{8,64})(:(?<vout>[0-9]{1,6}))?$")]
    private static partial Regex QueryPattern();

    /// <summary>A search: empty (no filter), 8 to 64 leading hex digits of a mint txid, or a whole txid with <c>:vout</c>.</summary>
    private static bool TryParseQuery(string? text, out string? prefix, out int? vout)
    {
        prefix = null;
        vout = null;
        var t = text?.Trim().ToLowerInvariant();
        if (string.IsNullOrEmpty(t)) return true;
        var m = QueryPattern().Match(t);
        if (!m.Success) return false;
        if (m.Groups["vout"].Success)
        {
            if (m.Groups["hex"].Length != 64) return false;
            vout = int.Parse(m.Groups["vout"].Value);
        }
        prefix = m.Groups["hex"].Value;
        return true;
    }

    private static object View(string mintTxid, int vout, long collateralSats, long principalCents, int tier, int unlockHeight,
        int? mintHeight, string state, int tip, string? redeemTxid, int? redeemHeight, string? pendingRedeemTxid,
        DdVaultRow? row = null) => new
    {
        mintTxid,
        collateralVout = vout,
        collateralSats,
        principalCents,
        tier,
        unlockHeight,
        mintHeight,
        mintTime = Time(row?.MintTime),
        mintPriceMicroUsd = Price(row?.MintPriceMicroUsd),
        state,
        blocksToUnlock = Math.Max(0, unlockHeight - tip),
        redeemTxid = state == "redeemed" ? redeemTxid : null,
        redeemHeight = state == "redeemed" ? redeemHeight : null,
        redeemTime = state == "redeemed" ? Time(row?.RedeemTime) : null,
        redeemPriceMicroUsd = state == "redeemed" ? Price(row?.RedeemPriceMicroUsd) : null,
        pendingRedeemTxid,
    };

    public static async Task<IResult> RedeemNeeds(
        string mintTxid, int collateralVout, DigiDollarConfig config, [FromServices] DdIndexStore store, [FromServices] DdMempoolOverlay mempool,
        DdIndexStatus status, [FromServices] IDdChainSource source, CancellationToken ct)
    {
        if (!config.Enabled) return Disabled();
        if (!HexPattern().IsMatch(mintTxid ?? "") || collateralVout < 0) return Error(400, "invalid_outpoint");
        if (NotReady(status) is { } notReady) return notReady;

        var txid = mintTxid!.ToLowerInvariant();
        var tip = status.TipHeight!.Value;
        long principal;
        int unlock;
        string? reason = null;

        if (store.GetVault(txid, collateralVout) is { } row)
        {
            principal = row.PrincipalCents;
            unlock = row.UnlockHeight;
            if (row.RedeemTxid is not null) reason = "redeemed";
            else if (mempool.PendingRedeems.ContainsKey(new DdOutpointRef(txid, collateralVout))) reason = "redeem_pending";
        }
        else if (mempool.PendingMints.Values.SelectMany(v => v)
                     .FirstOrDefault(m => m.MintTxid.ToString() == txid && m.CollateralOutpoint.N == (uint)collateralVout) is { } pending)
        {
            principal = pending.PrincipalCents;
            unlock = pending.UnlockHeight;
            reason = "not_mined";
        }
        else
        {
            return Error(404, "vault_not_found");
        }
        if (reason is null && tip < unlock) reason = "not_unlocked";

        DdProtectionStatus protection;
        try
        {
            protection = await source.GetProtectionStatusAsync(ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return Error(502, "node_error");
        }

        var bps = protection.ErrRatioBps;
        if (bps is <= 0 or > 10_000) return Error(502, "node_error");
        long? burn = bps is null ? null : bps == 10_000 ? principal : (long)(((Int128)principal * 10_000 + bps.Value - 1) / bps.Value);
        if (reason is null && bps is null) reason = "err_unavailable";

        return Results.Json(new
        {
            height = tip,
            mintTxid = txid,
            collateralVout,
            principalCents = principal,
            unlockHeight = unlock,
            blocksToUnlock = Math.Max(0, unlock - tip),
            canRedeem = reason is null,
            reason,
            health = protection.Health,
            errActive = protection.Health < 100,
            errRatioBps = bps,
            requiredBurnCents = burn,
            requiredBurnPer10000 = protection.RequiredBurnPer10000,
        });
    }
}
