using DigiByte.Crypto.DigiDollar;
using DigiByte.Crypto.KeyGeneration;
using DigiByte.Wallet.Models;
using DigiByte.Wallet.Storage;

namespace DigiByte.Wallet.Services.DigiDollarMint;

/// <summary>
/// <see cref="IDigiDollarMintService"/>: quotes, mints, vaults and redeems for the active seed wallet. The keys stay in this
/// process (Principles I and II); the node API sees txids, owner public keys (in the by-owner POST body only) and signed
/// transactions. The state lives in the same encrypted blob as the send service's, under the store's one shared gate.
/// Split by concern: quote and mint, vaults and the attempt watcher, redeem.
/// </summary>
public sealed partial class DigiDollarMintService : IDigiDollarMintService
{
    /// <summary>Blocks after the build height that a mint can still be mined (Core's confirmation buffer).</summary>
    public const int MintWindowBlocks = DigiDollarConsensus.MintLockConfirmationBufferBlocks;

    /// <summary>Seconds per block for unlock-date estimates.</summary>
    public const int SecondsPerBlock = 15;

    private readonly IDdSessionProvider _sessions;
    private readonly IDigiDollarNodeApi _api;
    private readonly DigiDollarStore _store;
    private readonly IDdFeeSource _fees;
    private readonly Func<DateTimeOffset> _now;
    private MintTotals _totals;

    public DigiDollarMintService(
        IDdSessionProvider sessions, IDigiDollarNodeApi api, DigiDollarStore store, IDdFeeSource fees,
        Func<DateTimeOffset>? clock = null)
    {
        _sessions = sessions;
        _api = api;
        _store = store;
        _fees = fees;
        _now = clock ?? (() => DateTimeOffset.UtcNow);
    }

    public event Action? Changed;

    private void RaiseChanged() => Changed?.Invoke();

    // ------------------------------------------------------------------ session

    /// <summary>The unlocked seed wallet this call works on, with its DigiDollar network parameters and store secret.</summary>
    private sealed record Ctx(DdWalletSession Session, DigiDollarKeyDerivation Hd, DigiDollarNetwork Network, string Secret);

    /// <summary>Null for a missing, locked, multisig, watch-only or private-key wallet, or an unknown network.</summary>
    private Ctx? Resolve()
    {
        var session = _sessions.GetDigiDollarSession();
        if (session is not { Kind: DdWalletKind.Seed, Derivation: { } hd }) return null;
        var network = session.Network switch
        {
            "mainnet" => DigiDollarConsensus.Mainnet,
            "testnet" => DigiDollarConsensus.Testnet,
            "regtest" => DigiDollarConsensus.Regtest,
            _ => null,
        };
        // The derivation encodes mainnet or testnet; regtest uses the testnet derivation (coin type 1).
        if (network is null || (network.IsMainnet != (hd.Network == "mainnet"))) return null;
        return new Ctx(session, hd, network, DigiDollarStore.DeriveStoreSecret(hd.StorageKeyMaterial()));
    }

    private static MintRefusal NotSupported => new(MintRefusalReason.WalletNotSupported);

    private async Task<DigiDollarState> LoadStateAsync(Ctx c)
    {
        var state = await _store.LoadAsync(c.Session.WalletId, c.Secret);
        if (state is not null) return state;
        state = new DigiDollarState
        {
            Account = DigiDollarAccount.Create(c.Session.WalletId, c.Network.IsMainnet ? DdNetwork.Mainnet : DdNetwork.Testnet, _now()),
        };
        await SaveAsync(c, state);
        return state;
    }

    private Task SaveAsync(Ctx c, DigiDollarState state) => _store.SaveAsync(state, c.Secret);

    /// <summary>
    /// Run one load-change-save under the store's gate, which the send service shares, so neither overwrites the other.
    /// Never nest: a call inside <paramref name="work"/> must not take the gate again.
    /// </summary>
    private async Task<T> Gated<T>(Func<Task<T>> work, CancellationToken ct)
    {
        await _store.Gate.WaitAsync(ct);
        try { return await work(); }
        finally { _store.Gate.Release(); }
    }

    /// <summary>
    /// A read that changes nothing. The saved state is one storage entry, so a read without the gate sees a whole saved state; it
    /// needn't wait behind a vault refresh holding the gate over its network reads (a page opened from the hub drew seconds late).
    /// A wallet with nothing saved yet goes through the gate, as its first load saves. Anything that spends or reserves coins
    /// still runs under the gate.
    /// </summary>
    private async Task<T> ReadAsync<T>(Ctx c, Func<DigiDollarState, T> read, CancellationToken ct)
    {
        if (await _store.LoadAsync(c.Session.WalletId, c.Secret) is { } saved) return read(saved);
        return await Gated(async () => read(await LoadStateAsync(c)), ct);
    }

    /// <summary>DGB and DigiDollar outputs held by pending mint attempts, pending redeems and pending DigiDollar sends.</summary>
    internal static HashSet<DdOutpoint> Reserved(DigiDollarState state) =>
        state.MintReservedOutpoints()
            .Concat(state.PendingSends.Where(p => p.Status != DdTxStatus.Failed).SelectMany(p => p.SpentOutpoints))
            .ToHashSet();

    // ------------------------------------------------------------------ labs switch and reminders

    public async Task<bool> GetLabsMintEnabledAsync(CancellationToken ct = default)
    {
        if (Resolve() is not { } c) return false;
        return await ReadAsync(c, s => s.LabsMintEnabled, ct);
    }

    public async Task SetLabsMintEnabledAsync(bool enabled, CancellationToken ct = default)
    {
        if (Resolve() is not { } c) return;
        await Gated(async () =>
        {
            var state = await LoadStateAsync(c);
            if (state.LabsMintEnabled != enabled) await SaveAsync(c, state with { LabsMintEnabled = enabled });
            return true;
        }, ct);
        RaiseChanged();
    }

    public MintTotals GetTotals() => _totals;

    public async Task<MintAttempt?> GetLatestMintAttemptAsync(CancellationToken ct = default)
    {
        if (Resolve() is not { } c) return null;
        return await ReadAsync(c, s => s.MintAttempts.MaxBy(a => a.CreatedAt), ct);
    }

    public async Task<long> GetPendingRedeemBurnCentsAsync(CancellationToken ct = default)
    {
        if (Resolve() is not { } c) return 0;
        return await ReadAsync(c, s => s.PendingRedeems.Sum(r => r.BurnCents), ct);
    }
}
