using DigiByte.Crypto.KeyGeneration;
using DigiByte.Wallet.Models;

namespace DigiByte.Wallet.Services.DigiDollarMint;

public sealed partial class DigiDollarMintService
{
    /// <summary>US3: the cached list, with local attempts and redeems applied, and no network call (FR-015, FR-018).</summary>
    public async Task<VaultList> GetVaultsAsync(CancellationToken ct = default)
    {
        if (Resolve() is not { } c) return VaultList.Empty;
        var seq = ++_listSeq; // taken before the read: a refresh saving meanwhile lists later, so its totals win
        return await ReadAsync(c, s => ListOf(s, seq), ct);
    }

    /// <summary>
    /// US3 and US4: read every owner key's vaults, watch the mint attempts and pending redeems, and cache the result. A failed
    /// read keeps the last list, marked stale with its cause; it never releases a coin or returns a partial list (FR-018, FR-020).
    /// </summary>
    public async Task<VaultList> RefreshVaultsAsync(CancellationToken ct = default)
    {
        if (Resolve() is not { } c) return VaultList.Empty;
        var list = await Gated(() => RefreshAllLockedAsync(c, ct), ct);
        RaiseChanged();
        return list;
    }

    /// <summary>This wallet's vaults, then any watched DigiByte Core accounts' (a Core failure never touches this wallet's list).</summary>
    private async Task<VaultList> RefreshAllLockedAsync(Ctx c, CancellationToken ct)
    {
        var own = await RefreshLockedAsync(c, ct);
        var state = await LoadStateAsync(c);
        if (state.CoreWatches.Count == 0 && state.CoreVaultCache is null) return own;
        await RefreshCoreLockedAsync(c, state, ct);
        return ListOf(await LoadStateAsync(c));
    }

    private async Task<VaultList> RefreshLockedAsync(Ctx c, CancellationToken ct)
    {
        var state = await LoadStateAsync(c);
        var keys = VaultTracker.OwnerKeys(state, c.Hd.CoinType, (i, coin) => OwnerKeyHex(c, i, coin));
        if (keys.Count == 0) return ListOf(state);

        var read = await _api.GetVaultsByOwnerAsync(keys.Keys.ToList(), ct);
        if (read.Value is not { } answer)
        {
            var cause = read.Unavailable ?? MintUnavailable.Unreachable;
            var cache = state.VaultCache ?? new VaultCache([], 0, null);
            state = state with { VaultCache = cache with { Stale = true, StaleCause = cause } };
            await SaveAsync(c, state);
            return ListOf(state);
        }

        var tip = answer.Height;
        var attempts = await new MintAttemptWatcher(_api, _fees).WatchAsync(state.MintAttempts, answer, tip, ct);
        var nodeVaults = answer.Vaults.SelectMany(kv => kv.Value.Select(v => (Key: kv.Key, Vault: v))).ToList();
        var redeems = await WatchRedeemsAsync(state.PendingRedeems, nodeVaults.Select(x => x.Vault), tip, ct);
        var pendingRedeemKeys = redeems.Select(r => r.Vault).ToHashSet();

        var fromNode = nodeVaults
            .Where(x => keys.ContainsKey(x.Key))
            .Select(x => VaultTracker.FromNode(x.Vault, x.Key, keys[x.Key], tip,
                pendingRedeemKeys.Contains(new VaultKey(x.Vault.MintTxid, x.Vault.CollateralVout))));
        var vaults = VaultTracker.Merge(fromNode, attempts, tip);

        state = state with
        {
            MintAttempts = attempts,
            PendingRedeems = redeems,
            VaultCache = new VaultCache(vaults, tip, _now()),
        };
        await SaveAsync(c, state);
        return ListOf(state);
    }

    /// <summary>
    /// A broadcast redeem leaves the list once the node shows the vault redeemed. One the node no longer has is rebroadcast
    /// once; a reject of that rebroadcast, or still nothing a full mint window later, releases its coins.
    /// </summary>
    private async Task<IReadOnlyList<PendingRedeem>> WatchRedeemsAsync(
        IReadOnlyList<PendingRedeem> redeems, IEnumerable<NodeVault> nodeVaults, int tip, CancellationToken ct)
    {
        if (redeems.Count == 0) return redeems;
        var byKey = new Dictionary<VaultKey, NodeVault>();
        foreach (var v in nodeVaults) byKey.TryAdd(new VaultKey(v.MintTxid, v.CollateralVout), v);

        var kept = new List<PendingRedeem>();
        foreach (var r in redeems)
        {
            byKey.TryGetValue(r.Vault, out var node);
            if (node?.State == "redeemed") continue;
            if (node?.PendingRedeemTxid is not null) { kept.Add(r); continue; }

            DdTxState status;
            try { status = (await _api.GetTxStatusAsync(r.Txid, ct)).State; }
            catch (DdBackendUnavailableException) { kept.Add(r); continue; }
            if (status != DdTxState.Unknown) { kept.Add(r); continue; }

            if (!r.Rebroadcasted)
            {
                try
                {
                    await _api.BroadcastAsync(r.RawTxHex, ct);
                    kept.Add(r with { Rebroadcasted = true });
                }
                catch (DdApiException) { /* rejected: release */ }
                catch (DdBackendUnavailableException) { kept.Add(r); }
            }
            else if (tip <= r.BroadcastHeight + MintWindowBlocks)
            {
                kept.Add(r);
            }
        }
        return kept;
    }

    /// <summary>
    /// US3: search this wallet's external DigiDollar keys for vaults (research R7, FR-017): coin type 20 and Core's 0 on
    /// mainnet, 1 on testnet, from index 0 to the last used index + 20, extended while a batch finds a vault.
    /// </summary>
    public async Task<VaultList> RestoreVaultsAsync(IProgress<VaultRestoreProgress>? progress = null, CancellationToken ct = default)
    {
        if (Resolve() is not { } c) return VaultList.Empty;
        var list = await Gated(async () =>
        {
            var state = await LoadStateAsync(c);
            var coinTypes = new List<int> { c.Hd.CoinType };
            if (c.Network.IsMainnet && c.Hd.CoinType != DigiDollarKeyDerivation.CoreMainnetCoinType)
                coinTypes.Add(DigiDollarKeyDerivation.CoreMainnetCoinType);

            var found = new List<(int CoinType, int Index)>();
            var checkedKeys = 0;
            foreach (var coin in coinTypes)
            {
                var lastUsed = coin == c.Hd.CoinType
                    ? OwnerKeyAllocator.LastUsedIndex(state, coin)
                    : state.Addresses.Where(a => a.CoinType == coin && a.Chain == DigiDollarChain.Receive).Select(a => a.Index)
                        .Concat((state.VaultCache?.Vaults ?? []).Where(v => v.OwnerCoinType == coin).Select(v => v.OwnerIndex))
                        .DefaultIfEmpty(-1).Max();
                var end = lastUsed + OwnerKeyAllocator.Gap;
                var next = 0;
                while (next <= end)
                {
                    var last = Math.Min(end, next + DigiDollarNodeApiClient.MaxOwnerKeysPerRequest - 1);
                    var batch = Enumerable.Range(next, last - next + 1).ToDictionary(i => OwnerKeyHex(c, i, coin), i => i,
                        StringComparer.OrdinalIgnoreCase);
                    var read = await _api.GetVaultsByOwnerAsync(batch.Keys.ToList(), ct);
                    if (read.Value is not { } answer)
                    {
                        var cache = state.VaultCache ?? new VaultCache([], 0, null);
                        return ListOf(state with { VaultCache = cache with { Stale = true, StaleCause = read.Unavailable ?? MintUnavailable.Unreachable } });
                    }
                    foreach (var (key, vaults) in answer.Vaults)
                    {
                        if (vaults.Count == 0 || !batch.TryGetValue(key, out var index)) continue;
                        found.Add((coin, index));
                        end = Math.Max(end, index + OwnerKeyAllocator.Gap);
                    }
                    checkedKeys += batch.Count;
                    progress?.Report(new VaultRestoreProgress(checkedKeys, found.Count));
                    next = last + 1;
                }
            }

            state = RecordOwners(c, state, found);
            await SaveAsync(c, state);
            return await RefreshAllLockedAsync(c, ct);
        }, ct);
        RaiseChanged();
        return list;
    }

    /// <summary>Marks each found index as an owner key (so it is never handed out to receive and refresh asks about it).</summary>
    private DigiDollarState RecordOwners(Ctx c, DigiDollarState state, IEnumerable<(int CoinType, int Index)> found)
    {
        var addresses = state.Addresses.ToList();
        var nextReceive = state.Account.NextReceiveIndex;
        foreach (var (coin, index) in found.Distinct())
        {
            int? coinType = coin == c.Hd.CoinType ? null : coin;
            var at = addresses.FindIndex(a => a.CoinType == coinType && a.Chain == DigiDollarChain.Receive && a.Index == index);
            if (at >= 0)
            {
                addresses[at] = addresses[at] with { Role = DigiDollarAddressRole.Owner };
            }
            else
            {
                var hd = c.Hd.WithCoinType(coin);
                addresses.Add(new DigiDollarAddress
                {
                    WalletId = c.Session.WalletId,
                    Address = hd.GetAddress(hd.Derive(DigiDollarChain.Receive, index)),
                    Chain = DigiDollarChain.Receive,
                    Index = index,
                    CoinType = coinType,
                    Role = DigiDollarAddressRole.Owner,
                    CreatedAt = _now(),
                });
            }
            if (coinType is null) nextReceive = Math.Max(nextReceive, index + 1);
        }
        return state with
        {
            Addresses = addresses,
            Account = state.Account with { NextReceiveIndex = nextReceive },
        };
    }

    /// <summary>
    /// The x-only owner key (lowercase hex) at an external index: what the by-owner read is keyed on. Derived once per wallet,
    /// coin type and index: every vault refresh needs all of them, and deriving ~20 took ~0.7 s of the browser's one thread each
    /// time. Public keys only, and the saved vault list holds them anyway.
    /// </summary>
    private string OwnerKeyHex(Ctx c, int index, int coinType)
    {
        var at = (c.Session.WalletId, coinType, index);
        lock (_ownerKeys)
            if (_ownerKeys.TryGetValue(at, out var known)) return known;
        var hex = Convert.ToHexString(c.Hd.WithCoinType(coinType).Derive(DigiDollarChain.Receive, index).InternalKey.ToBytes()).ToLowerInvariant();
        lock (_ownerKeys) _ownerKeys[at] = hex;
        return hex;
    }

    private readonly Dictionary<(string WalletId, int CoinType, int Index), string> _ownerKeys = new();

    /// <summary>Orders the lists made, so totals from a read that started before a refresh never replace the refresh's.</summary>
    private long _listSeq, _totalsSeq;

    private VaultList ListOf(DigiDollarState state) => ListOf(state, ++_listSeq);

    private VaultList ListOf(DigiDollarState state, long seq)
    {
        var vaults = VaultTracker.Compose(state);
        if (seq > _totalsSeq)
        {
            _totalsSeq = seq;
            _totals = VaultTracker.Totals(vaults);
        }
        var cache = state.VaultCache;
        // A Core account built on this wallet's own seed finds the same vaults as the wallet's restore search (Core's coin type 0
        // on mainnet): each is listed once, as the wallet's own, since the wallet can redeem it.
        var own = vaults.Select(v => v.Key).ToHashSet();
        return new VaultList(vaults, cache?.Stale ?? false, cache?.StaleCause, cache?.LastConfirmedAt, cache?.Height ?? 0)
        {
            CoreVaults = (state.CoreVaultCache?.Vaults ?? []).Where(v => !own.Contains(v.Key)).ToList(),
            CoreStale = state.CoreVaultCache?.Stale ?? false,
            CoreStaleCause = state.CoreVaultCache?.StaleCause,
            CoreLastConfirmedAt = state.CoreVaultCache?.LastConfirmedAt,
        };
    }

    // ------------------------------------------------------------------ reminders (FR-047, research R11)

    public async Task SetReminderAsync(VaultKey vault, bool enabled, CancellationToken ct = default)
    {
        if (Resolve() is not { } c) return;
        await Gated(async () =>
        {
            var state = await LoadStateAsync(c);
            var reminders = state.Reminders.Where(r => r.Vault != vault).ToList();
            var old = state.Reminders.FirstOrDefault(r => r.Vault == vault);
            reminders.Add(new UnlockReminder(vault, enabled, old?.ShownAt));
            await SaveAsync(c, state with { Reminders = reminders });
            return true;
        }, ct);
        RaiseChanged();
    }

    /// <summary>On unless turned off: a vault with no reminder saved reminds (a restored vault, or one minted elsewhere).</summary>
    public async Task<bool> IsReminderOnAsync(VaultKey vault, CancellationToken ct = default) =>
        Resolve() is not { } c || await ReadAsync(c, s => !s.Reminders.Any(r => r.Vault == vault && !r.Enabled), ct);

    /// <summary>Unlockable vaults whose reminder is on (the default) and not yet shown; each is returned once.</summary>
    public async Task<IReadOnlyList<Vault>> TakeDueRemindersAsync(CancellationToken ct = default)
    {
        if (Resolve() is not { } c) return [];
        return await Gated(async () =>
        {
            var state = await LoadStateAsync(c);
            var byKey = state.Reminders.ToDictionary(r => r.Vault);
            var due = VaultTracker.Compose(state)
                .Where(v => v.State == VaultState.Unlockable
                            && !(byKey.TryGetValue(v.Key, out var r) && (!r.Enabled || r.ShownAt is not null)))
                .ToList();
            if (due.Count == 0) return (IReadOnlyList<Vault>)due;

            foreach (var v in due) byKey[v.Key] = new UnlockReminder(v.Key, true, _now());
            await SaveAsync(c, state with { Reminders = byKey.Values.ToList() });
            return due;
        }, ct);
    }
}
