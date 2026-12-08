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
                    state, tip, r.RedeemTxid, r.RedeemHeight, pendingRedeem));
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
        [FromServices] DdMempoolOverlay mempool, DdIndexStatus status)
    {
        if (!config.Enabled) return Disabled();
        if (!TryParseState(state, out var filter)) return Error(400, "invalid_state", "state is one of open, unlockable, redeemed");
        var p = page ?? 1;
        var size = Math.Min(pageSize ?? DefaultListPageSize, MaxListPageSize);
        if (p < 1 || size < 1) return Error(400, "invalid_request", "page and pageSize start at 1");
        if (NotReady(status) is { } notReady) return notReady;

        var tip = status.TipHeight!.Value;
        var totals = store.GetVaultTotals(tip);
        var total = filter is { } f ? totals.Single(t => t.State == f).Count : totals.Sum(t => t.Count);
        var offset = (long)(p - 1) * size;
        var rows = offset >= total ? [] : store.GetVaultsPage(tip, filter, (int)offset, size);
        var pendingRedeems = mempool.PendingRedeems;

        return Results.Json(new
        {
            height = tip,
            state = filter is { } sf ? StateWord(sf) : null,
            page = p,
            pageSize = size,
            total,
            totals = totals.ToDictionary(t => StateWord(t.State), t => new
            {
                count = t.Count,
                principalCents = t.PrincipalCents,
                collateralSats = t.CollateralSats,
            }),
            vaults = rows.Select(r =>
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
                    mintHeight = r.MintHeight,
                    unlockHeight = r.UnlockHeight,
                    blocksToUnlock = Math.Max(0, r.UnlockHeight - tip),
                    state = StateWord(st),
                    redeemTxid = r.RedeemTxid,
                    redeemHeight = r.RedeemHeight,
                    pendingRedeemTxid = st == DdVaultState.Redeemed ? null
                        : pendingRedeems.GetValueOrDefault(new DdOutpointRef(r.MintTxid, r.CollateralVout)),
                };
            }),
        });
    }

    private static object View(string mintTxid, int vout, long collateralSats, long principalCents, int tier, int unlockHeight,
        int? mintHeight, string state, int tip, string? redeemTxid, int? redeemHeight, string? pendingRedeemTxid) => new
    {
        mintTxid,
        collateralVout = vout,
        collateralSats,
        principalCents,
        tier,
        unlockHeight,
        mintHeight,
        state,
        blocksToUnlock = Math.Max(0, unlockHeight - tip),
        redeemTxid = state == "redeemed" ? redeemTxid : null,
        redeemHeight = state == "redeemed" ? redeemHeight : null,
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
