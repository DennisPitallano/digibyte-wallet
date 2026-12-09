using DigiByte.Wallet.Models;

namespace DigiByte.Wallet.Services.DigiDollarMint;

/// <summary>An owner key the wallet asks the node about: where it sits on the external DigiDollar chain.</summary>
public readonly record struct OwnerKeyRef(int Index, int CoinType);

/// <summary>
/// Builds the vault list (research R7, data-model.md "Vault"). Vaults are keyed by (mint txid, collateral vout). Node answers
/// win for state; local mint attempts fill in vaults the node has not seen yet and the expired ones it cannot know about.
/// Pure: no I/O.
/// </summary>
public static class VaultTracker
{
    /// <summary>Every owner key the wallet has handed out or found: owner addresses, mint attempts and cached vaults.</summary>
    public static Dictionary<string, OwnerKeyRef> OwnerKeys(DigiDollarState state, int ownCoinType, Func<int, int, string> keyFor)
    {
        ArgumentNullException.ThrowIfNull(state);
        var keys = new Dictionary<string, OwnerKeyRef>(StringComparer.OrdinalIgnoreCase);
        foreach (var a in state.Addresses.Where(a => a.Role == DigiDollarAddressRole.Owner))
        {
            var coin = a.CoinType ?? ownCoinType;
            keys.TryAdd(keyFor(a.Index, coin), new OwnerKeyRef(a.Index, coin));
        }
        foreach (var a in state.MintAttempts) keys.TryAdd(a.OwnerKeyHex, new OwnerKeyRef(a.OwnerIndex, a.OwnerCoinType));
        foreach (var v in state.VaultCache?.Vaults ?? []) keys.TryAdd(v.OwnerKeyHex, new OwnerKeyRef(v.OwnerIndex, v.OwnerCoinType));
        return keys;
    }

    /// <summary>(tip − mint height) / (unlock − mint height), as a whole percent clamped to 0–100; 0 before the mint is mined.</summary>
    public static int Progress(int? mintHeight, int unlockHeight, int tip)
    {
        if (mintHeight is not int mint || unlockHeight <= mint) return mintHeight is null ? 0 : 100;
        var pct = (long)(tip - mint) * 100 / (unlockHeight - mint);
        return (int)Math.Clamp(pct, 0, 100);
    }

    /// <summary>One node vault as the wallet shows it.</summary>
    public static Vault FromNode(NodeVault n, string ownerKey, OwnerKeyRef owner, int tip, bool localRedeemPending)
    {
        var state = n.State switch
        {
            "pending" => VaultState.Pending,
            "open" => VaultState.Open,
            "unlockable" => n.PendingRedeemTxid is not null || localRedeemPending ? VaultState.RedeemPending : VaultState.Unlockable,
            "redeemed" => VaultState.Redeemed,
            _ => VaultState.Expired,
        };
        return new Vault
        {
            MintTxid = n.MintTxid,
            CollateralVout = n.CollateralVout,
            State = state,
            CollateralSats = n.CollateralSats,
            PrincipalCents = n.PrincipalCents,
            Tier = n.Tier,
            UnlockHeight = n.UnlockHeight,
            BlocksToUnlock = state is VaultState.Pending or VaultState.Open ? Math.Max(0, n.BlocksToUnlock) : 0,
            MintHeight = n.MintHeight,
            RedeemTxid = n.RedeemTxid,
            RedeemHeight = n.RedeemHeight,
            PendingRedeemTxid = n.PendingRedeemTxid,
            MintTime = n.MintTime,
            MintPriceMicroUsd = n.MintPriceMicroUsd,
            RedeemPriceMicroUsd = state == VaultState.Redeemed ? n.RedeemPriceMicroUsd : null,
            OwnerKeyHex = ownerKey.ToLowerInvariant(),
            OwnerIndex = owner.Index,
            OwnerCoinType = owner.CoinType,
            ProgressPercent = state is VaultState.Unlockable or VaultState.RedeemPending or VaultState.Redeemed
                ? 100
                : Progress(n.MintHeight, n.UnlockHeight, tip),
        };
    }

    /// <summary>A mint attempt the node does not list: Pending while it is watched, Expired (with its reason) once given up.</summary>
    public static Vault FromAttempt(MintAttempt a, int tip) => new()
    {
        MintTxid = a.Txid,
        CollateralVout = MintAttempt.CollateralVout,
        State = a.State == MintAttemptState.Expired ? VaultState.Expired : VaultState.Pending,
        CollateralSats = a.CollateralSats,
        PrincipalCents = a.AmountCents,
        Tier = a.Tier,
        UnlockHeight = a.UnlockHeight,
        BlocksToUnlock = Math.Max(0, a.UnlockHeight - tip),
        OwnerKeyHex = a.OwnerKeyHex,
        OwnerIndex = a.OwnerIndex,
        OwnerCoinType = a.OwnerCoinType,
        ExpiredReason = a.ExpiredReason,
        AttemptedAt = a.CreatedAt,
    };

    /// <summary>The node's vaults plus the local attempts it doesn't list, newest unlock first within each state group.</summary>
    public static List<Vault> Merge(IEnumerable<Vault> fromNode, IEnumerable<MintAttempt> attempts, int tip)
    {
        var byKey = new Dictionary<VaultKey, Vault>();
        foreach (var v in fromNode) byKey[v.Key] = v;
        foreach (var a in attempts)
        {
            var key = new VaultKey(a.Txid, MintAttempt.CollateralVout);
            if (!byKey.ContainsKey(key)) byKey[key] = FromAttempt(a, tip);
        }
        return byKey.Values.OrderBy(v => Rank(v.State)).ThenBy(v => v.UnlockHeight).ThenBy(v => v.MintTxid, StringComparer.Ordinal).ToList();
    }

    /// <summary>Re-applies local knowledge to a cached list: attempts recorded since, and redeems broadcast since.</summary>
    public static List<Vault> Compose(DigiDollarState state)
    {
        var cache = state.VaultCache;
        var tip = cache?.Height ?? 0;
        var pendingRedeems = state.PendingRedeems.Select(r => r.Vault).ToHashSet();
        var cached = (cache?.Vaults ?? []).Select(v =>
            v.State == VaultState.Unlockable && pendingRedeems.Contains(v.Key) ? v with { State = VaultState.RedeemPending } : v);
        // An attempt overrides a cached vault only when the cache still shows it as the attempt it was (not a node vault).
        var attemptKeys = state.MintAttempts.ToDictionary(a => new VaultKey(a.Txid, MintAttempt.CollateralVout));
        var list = cached.Select(v =>
            v.MintHeight is null && attemptKeys.TryGetValue(v.Key, out var a) && a.State == MintAttemptState.Expired
                ? FromAttempt(a, tip)
                : v);
        return Merge(list, state.MintAttempts, tip);
    }

    /// <summary>DGB locked and DigiDollar minted across Open and Unlockable vaults (FR-019).</summary>
    public static MintTotals Totals(IEnumerable<Vault> vaults)
    {
        long sats = 0, cents = 0;
        foreach (var v in vaults.Where(v => v.State is VaultState.Open or VaultState.Unlockable))
        {
            sats += v.CollateralSats;
            cents += v.PrincipalCents;
        }
        return new MintTotals(sats, cents);
    }

    private static int Rank(VaultState s) => s switch
    {
        VaultState.Unlockable => 0,
        VaultState.RedeemPending => 1,
        VaultState.Pending => 2,
        VaultState.Open => 3,
        VaultState.Redeemed => 4,
        _ => 5,
    };
}
