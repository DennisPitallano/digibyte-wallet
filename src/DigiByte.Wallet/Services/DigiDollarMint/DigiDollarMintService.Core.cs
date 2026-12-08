using DigiByte.Wallet.Models;
using NBitcoin;

namespace DigiByte.Wallet.Services.DigiDollarMint;

/// <summary>What adding DigiByte Core descriptors did.</summary>
/// <param name="Added">The accounts now watched from this paste (new, or an existing one with a new branch).</param>
/// <param name="Problem">Why nothing was added.</param>
/// <param name="Unavailable">Set when the accounts were saved but the node could not be asked yet.</param>
public sealed record CoreWatchResult(IReadOnlyList<CoreWatch> Added, CoreDescriptorProblem? Problem, MintUnavailable? Unavailable, VaultList List)
{
    /// <summary>Keys in the paste left out because they are for the other network (the rest were watched).</summary>
    public int SkippedOtherNetwork { get; init; }
}

public sealed partial class DigiDollarMintService
{
    /// <summary>
    /// Watch the DigiByte Core accounts in <paramref name="coreOutput"/> (Core's <c>listdescriptors</c> output) and look
    /// for their vaults. Public keys only: text holding a private key is refused whole and nothing of it is kept.
    /// </summary>
    public async Task<CoreWatchResult> AddCoreWatchAsync(string coreOutput, CancellationToken ct = default)
    {
        if (Resolve() is not { } c) return new([], CoreDescriptorProblem.NoneFound, null, VaultList.Empty);
        var read = CoreDescriptors.Read(coreOutput, _now(), c.Network.IsMainnet);
        if (read.Problem is { } problem) return new([], problem, null, await GetVaultsAsync(ct));

        var result = await Gated(async () =>
        {
            var state = await LoadStateAsync(c);
            state = state with { CoreWatches = CoreDescriptors.Merge(state.CoreWatches, read.Watches) };
            await SaveAsync(c, state);
            var down = await RefreshCoreLockedAsync(c, state, ct);
            return new CoreWatchResult(read.Watches, null, down, ListOf(await LoadStateAsync(c)))
            {
                SkippedOtherNetwork = read.SkippedOtherNetwork,
            };
        }, ct);
        RaiseChanged();
        return result;
    }

    /// <summary>Stop watching one Core account; its vaults leave the list.</summary>
    public async Task<VaultList> RemoveCoreWatchAsync(string id, CancellationToken ct = default)
    {
        if (Resolve() is not { } c) return VaultList.Empty;
        var list = await Gated(async () =>
        {
            var state = await LoadStateAsync(c);
            var cache = state.CoreVaultCache;
            state = state with
            {
                CoreWatches = state.CoreWatches.Where(w => w.Id != id).ToList(),
                CoreVaultCache = cache is null ? null : cache with { Vaults = cache.Vaults.Where(v => v.CoreWatchId != id).ToList() },
            };
            await SaveAsync(c, state);
            return ListOf(state);
        }, ct);
        RaiseChanged();
        return list;
    }

    /// <summary>The Core accounts watched on this wallet (saved, no network call).</summary>
    public async Task<IReadOnlyList<CoreWatch>> GetCoreWatchesAsync(CancellationToken ct = default) =>
        Resolve() is { } c ? await ReadAsync(c, s => s.CoreWatches, ct) : [];

    /// <summary>
    /// Every watched account's vaults, by the same gap search as a restore: each branch from index 0 to its last vault + 20,
    /// extended while a batch finds one. Saves the list; a failed read keeps the last one, marked stale, and returns why.
    /// </summary>
    private async Task<MintUnavailable?> RefreshCoreLockedAsync(Ctx c, DigiDollarState state, CancellationToken ct)
    {
        if (state.CoreWatches.Count == 0)
        {
            if (state.CoreVaultCache is not null) await SaveAsync(c, state with { CoreVaultCache = null });
            return null;
        }

        var lines = new List<CoreLine>();
        foreach (var w in state.CoreWatches)
        {
            ExtPubKey account;
            try { account = CoreDescriptors.Account(w); }
            catch (FormatException) { continue; }
            foreach (var branch in w.Branches)
            {
                var last = (state.CoreVaultCache?.Vaults ?? [])
                    .Where(v => v.CoreWatchId == w.Id && v.CoreBranch == branch).Select(v => v.OwnerIndex).DefaultIfEmpty(-1).Max();
                lines.Add(new CoreLine(w.Id, account, branch) { End = last + OwnerKeyAllocator.Gap });
            }
        }

        var found = new List<Vault>();
        var tip = 0;
        while (lines.Any(l => l.Next <= l.End))
        {
            var batch = new Dictionary<string, (CoreLine Line, int Index)>(StringComparer.OrdinalIgnoreCase);
            foreach (var line in lines.Where(l => l.Next <= l.End))
            {
                for (var i = line.Next; i <= line.End; i++) batch.TryAdd(CoreKeyHex(line, i), (line, i));
                line.Next = line.End + 1;
            }

            var read = await _api.GetVaultsByOwnerAsync(batch.Keys.ToList(), ct);
            if (read.Value is not { } answer)
            {
                var cause = read.Unavailable ?? MintUnavailable.Unreachable;
                var cache = state.CoreVaultCache ?? new VaultCache([], 0, null);
                await SaveAsync(c, state with { CoreVaultCache = cache with { Stale = true, StaleCause = cause } });
                return cause;
            }
            tip = Math.Max(tip, answer.Height);
            foreach (var (key, vaults) in answer.Vaults)
            {
                if (vaults.Count == 0 || !batch.TryGetValue(key, out var at)) continue;
                at.Line.End = Math.Max(at.Line.End, at.Index + OwnerKeyAllocator.Gap);
                found.AddRange(vaults.Select(v => VaultTracker.FromNode(v, key, new OwnerKeyRef(at.Index, -1), tip, false)
                    with { CoreWatchId = at.Line.WatchId, CoreBranch = at.Line.Branch }));
            }
        }

        var list = VaultTracker.Merge(found.Select(v => v with
        {
            ProgressPercent = v.State is VaultState.Pending or VaultState.Open ? VaultTracker.Progress(v.MintHeight, v.UnlockHeight, tip) : v.ProgressPercent,
        }), [], tip);
        await SaveAsync(c, state with { CoreVaultCache = new VaultCache(list, tip, _now()) });
        return null;
    }

    /// <summary>One branch of a watched account being searched: the next index to ask and the last one the gap reaches.</summary>
    private sealed class CoreLine(string watchId, ExtPubKey account, int branch)
    {
        public string WatchId { get; } = watchId;
        public ExtPubKey Account { get; } = account;
        public int Branch { get; } = branch;
        public int Next { get; set; }
        public int End { get; set; }
    }

    /// <summary>A Core owner key, derived once per account, branch and index (public derivation, but slow in the browser).</summary>
    private string CoreKeyHex(CoreLine line, int index)
    {
        var at = (line.WatchId, line.Branch, index);
        lock (_coreKeys)
            if (_coreKeys.TryGetValue(at, out var known)) return known;
        var hex = CoreDescriptors.OwnerKeyHex(line.Account, line.Branch, index);
        lock (_coreKeys) _coreKeys[at] = hex;
        return hex;
    }

    private readonly Dictionary<(string WatchId, int Branch, int Index), string> _coreKeys = new();
}
