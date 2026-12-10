using System.Security.Cryptography;
using System.Text;
using DigiByte.Crypto.KeyGeneration;
using DigiByte.Wallet.Models;
using DigiByte.Wallet.Services;
using DigiByte.Wallet.Storage;
using NBitcoin;

namespace DigiByte.Wallet.Tests;

internal sealed class TestMemoryStorage : ISecureStorage
{
    private readonly Dictionary<string, string> _data = new();
    public Task<string?> GetAsync(string key) => Task.FromResult(_data.TryGetValue(key, out var v) ? v : null);
    public Task SetAsync(string key, string value) { _data[key] = value; return Task.CompletedTask; }
    public Task RemoveAsync(string key) { _data.Remove(key); return Task.CompletedTask; }
    public Task<bool> ContainsKeyAsync(string key) => Task.FromResult(_data.ContainsKey(key));
    public Task ClearAsync() { _data.Clear(); return Task.CompletedTask; }
    public Task<List<string>> GetKeysWithPrefixAsync(string prefix) =>
        Task.FromResult(_data.Keys.Where(k => k.StartsWith(prefix, StringComparison.Ordinal)).ToList());
}

/// <summary>Real AES-256-GCM keyed by SHA-256 of the secret; decrypt returns null on a wrong key or corrupt data.</summary>
internal sealed class TestAesCrypto : LegacyCryptoBase
{
    private static byte[] Key(string pin) => SHA256.HashData(Encoding.UTF8.GetBytes(pin));

    public override Task<byte[]> EncryptAsync(byte[] plaintext, string pin)
    {
        var nonce = RandomNumberGenerator.GetBytes(12);
        var tag = new byte[16];
        var cipher = new byte[plaintext.Length];
        using var aes = new AesGcm(Key(pin), 16);
        aes.Encrypt(nonce, plaintext, cipher, tag);
        return Task.FromResult(nonce.Concat(tag).Concat(cipher).ToArray());
    }

    public override Task<byte[]?> DecryptAsync(byte[] ciphertext, string pin)
    {
        try
        {
            if (ciphertext.Length < 28) return Task.FromResult<byte[]?>(null);
            var plain = new byte[ciphertext.Length - 28];
            using var aes = new AesGcm(Key(pin), 16);
            aes.Decrypt(ciphertext[..12], ciphertext[28..], ciphertext[12..28], plain);
            return Task.FromResult<byte[]?>(plain);
        }
        catch (CryptographicException)
        {
            return Task.FromResult<byte[]?>(null);
        }
    }
}

internal sealed class FakeSessionProvider : IDdSessionProvider
{
    public DdWalletSession? Session { get; set; }
    public DdWalletSession? GetDigiDollarSession() => Session;

    public const string Mnemonic =
        "abandon abandon abandon abandon abandon abandon abandon abandon abandon abandon abandon about";

    public static DigiDollarKeyDerivation Derivation(string network = "testnet", string passphrase = "") =>
        new(new Mnemonic(Mnemonic, Wordlist.English), passphrase, network);

    public static FakeSessionProvider Seed(string walletId = "w1", string network = "testnet", string passphrase = "") =>
        new() { Session = new DdWalletSession(walletId, DdWalletKind.Seed, network, Derivation(network, passphrase)) };

    /// <summary>A seed session from a mnemonic generated at run time, so no test key or seed is written in source (spec 016 T018).</summary>
    public static FakeSessionProvider Fresh(string walletId = "w1", string network = "testnet")
    {
        var mnemonic = new Mnemonic(Wordlist.English, WordCount.Twelve);
        // Regtest uses the testnet derivation (coin type 1).
        var derivation = new DigiDollarKeyDerivation(mnemonic, "", network == "mainnet" ? "mainnet" : "testnet");
        return new() { Session = new DdWalletSession(walletId, DdWalletKind.Seed, network, derivation) };
    }

    public static FakeSessionProvider Kind(DdWalletKind kind, string walletId = "w1", string network = "testnet") =>
        new() { Session = new DdWalletSession(walletId, kind, network, null) };
}

internal sealed class FakeDdFeeSource : IDdFeeSource
{
    public List<DdFeeUtxo> Utxos { get; } = [];
    public Script ChangeScript { get; } = new Key(Enumerable.Repeat((byte)91, 32).ToArray()).PubKey.WitHash.ScriptPubKey;

    /// <summary>Add a P2WPKH DGB output owned by a deterministic test key.</summary>
    public DdFeeUtxo Add(int n, long sats, int confirmations = 6)
    {
        var key = new Key(Enumerable.Repeat((byte)(n + 1), 32).ToArray());
        var u = new DdFeeUtxo(n.ToString("x").PadLeft(64, 'f'), 0, sats, confirmations, key);
        Utxos.Add(u);
        return u;
    }

    /// <summary>While set, reading the DGB coins fails as an unreachable source does.</summary>
    public bool ReadFails { get; set; }

    public Task<IReadOnlyList<DdFeeUtxo>> GetFeeUtxosAsync(CancellationToken ct) => ReadFails
        ? throw new DdBackendUnavailableException("test: DGB coins unreadable")
        : Task.FromResult<IReadOnlyList<DdFeeUtxo>>(Utxos.ToList());

    public Task<Script> GetDgbChangeScriptAsync(CancellationToken ct) => Task.FromResult(ChangeScript);

    public int ChangeMarkedUsed { get; private set; }

    public Task MarkDgbChangeUsedAsync()
    {
        ChangeMarkedUsed++;
        return Task.CompletedTask;
    }

    /// <summary>Add an unconfirmed output (never chosen for a mint, FR-007).</summary>
    public DdFeeUtxo AddUnconfirmed(int n, long sats) => Add(n, sats, confirmations: 0);

    private int _nextInternal;

    /// <summary>Every internal script handed out, in order.</summary>
    public List<Script> FreshScripts { get; } = [];

    public Task<IReadOnlyList<Script>> GetFreshInternalScriptsAsync(int count, CancellationToken ct)
    {
        var list = new List<Script>();
        for (var i = 0; i < count; i++)
        {
            var key = new Key(SHA256.HashData(Encoding.UTF8.GetBytes("internal-" + _nextInternal++)));
            list.Add(key.PubKey.WitHash.ScriptPubKey);
        }
        FreshScripts.AddRange(list);
        return Task.FromResult<IReadOnlyList<Script>>(list);
    }
}

/// <summary>An in-memory DigiDollar backend behind <see cref="IDigiDollarNodeApi"/>.</summary>
internal sealed class FakeDdNodeApi : IDigiDollarNodeApi
{
    public NetworkHealth Health { get; set; } = new()
    {
        Available = true, DeploymentActive = true, NodeHeight = 1000, NetworkHeight = 1000,
        OraclePriceMicroUsd = 6310, OracleHeight = 998,
    };

    public bool Down { get; set; }
    public int? FailAfterDataCalls { get; set; }
    public Dictionary<string, List<DigiDollarUtxo>> Utxos { get; } = new();
    public List<DdHistoryEntry> History { get; } = []; // newest first

    public List<int> UtxoBatchSizes { get; } = [];
    public List<int> HistoryBatchSizes { get; } = [];
    public int DataCalls => UtxoBatchSizes.Count + HistoryBatchSizes.Count;

    public List<string> Broadcasts { get; } = [];
    public Dictionary<string, DdTxStatusResult> Statuses { get; } = new();
    public string? BroadcastError { get; set; }
    public bool BroadcastDown { get; set; }
    public bool StatusDown { get; set; }

    public Task<NetworkHealth> GetHealthAsync(CancellationToken ct) =>
        Task.FromResult(Down ? new NetworkHealth { Available = false } : Health);

    private void GuardData()
    {
        if (Down) throw new DdBackendUnavailableException("down");
        if (FailAfterDataCalls is { } n && DataCalls > n) throw new DdBackendUnavailableException("failed mid-way");
    }

    public Task<IReadOnlyDictionary<string, IReadOnlyList<DigiDollarUtxo>>> GetUtxosAsync(
        IReadOnlyCollection<string> addresses, int minConf, CancellationToken ct)
    {
        UtxoBatchSizes.Add(addresses.Count);
        GuardData();
        var result = new Dictionary<string, IReadOnlyList<DigiDollarUtxo>>();
        foreach (var a in addresses)
            result[a] = Utxos.TryGetValue(a, out var l) ? l.Where(u => u.Confirmations >= minConf).ToList() : [];
        return Task.FromResult<IReadOnlyDictionary<string, IReadOnlyList<DigiDollarUtxo>>>(result);
    }

    public Task<DdHistoryResult> GetHistoryAsync(IReadOnlyCollection<string> addresses, int count, string? before, CancellationToken ct)
    {
        HistoryBatchSizes.Add(addresses.Count);
        GuardData();
        var set = addresses.ToHashSet();
        var matching = History
            .Where(h => h.DdInputs.Any(i => set.Contains(i.Address)) || h.DdOutputs.Any(o => set.Contains(o.Address)))
            .ToList();
        var start = before is null ? 0 : matching.FindIndex(h => h.Txid == before) + 1;
        var page = matching.Skip(start).Take(count).ToList();
        var next = start + page.Count < matching.Count && page.Count > 0 ? page[^1].Txid : null;
        return Task.FromResult(new DdHistoryResult(page, next));
    }

    public Task<DdTxStatusResult> GetTxStatusAsync(string txid, CancellationToken ct)
    {
        if (StatusDown || Down) throw new DdBackendUnavailableException("down");
        return Task.FromResult(Statuses.TryGetValue(txid, out var s) ? s : new DdTxStatusResult(DdTxState.Unknown, 0));
    }

    /// <summary>Runs as a broadcast arrives, before any failure: stands in for the chain moving between confirm and block.</summary>
    public Action? OnBroadcast { get; set; }

    public Task<string> BroadcastAsync(string rawTxHex, CancellationToken ct)
    {
        OnBroadcast?.Invoke();
        if (Down || BroadcastDown) throw new DdBackendUnavailableException("down");
        if (BroadcastError is not null) throw new DdApiException(BroadcastError, 400);
        Broadcasts.Add(rawTxHex);
        return Task.FromResult("broadcast-" + Broadcasts.Count);
    }

    // ---------- mint and redeem reads (spec 016) ----------

    /// <summary>The chain tip the reads report (the health's node height).</summary>
    public int Height
    {
        get => Health.NodeHeight;
        set => Health = Health with { NodeHeight = value, NetworkHeight = value };
    }

    /// <summary>When set, every mint read answers with this cause.</summary>
    public MintUnavailable? ReadsDown { get; set; }

    /// <summary>What <c>GetOracleStatusAsync</c> answers; null answers "no node".</summary>
    public DigiByte.Wallet.Services.DigiDollarMint.DdOracleStatus? OracleStatus { get; set; }

    public int OracleReads { get; private set; }

    public Task<DdRead<DigiByte.Wallet.Services.DigiDollarMint.DdOracleStatus>> GetOracleStatusAsync(CancellationToken ct)
    {
        OracleReads++;
        return Task.FromResult(OracleStatus is { } s
            ? DdRead<DigiByte.Wallet.Services.DigiDollarMint.DdOracleStatus>.Of(s)
            : DdRead<DigiByte.Wallet.Services.DigiDollarMint.DdOracleStatus>.Down(MintUnavailable.NoNodeForNetwork));
    }

    /// <summary>The estimate answer; by default a consistent estimate for the asked amount and tier at <see cref="Height"/>.</summary>
    public Func<long, int, DdRead<DigiByte.Crypto.DigiDollar.Models.CollateralEstimate>>? EstimateFor { get; set; }

    public List<(long Cents, int Tier)> EstimateCalls { get; } = [];

    public Dictionary<string, List<NodeVault>> VaultsByKey { get; } = new(StringComparer.OrdinalIgnoreCase);

    public List<IReadOnlyList<string>> VaultCalls { get; } = [];

    /// <summary>When set, only the by-owner read answers with this cause (the other mint reads still answer).</summary>
    public MintUnavailable? VaultReadsDown { get; set; }

    /// <summary>Every owner key asked for, in order.</summary>
    public IEnumerable<string> OwnerKeysAsked => VaultCalls.SelectMany(c => c);

    public Dictionary<(string Txid, int Vout), DdRead<RedeemNeeds>> Needs { get; } = new();

    public List<(string Txid, int Vout)> NeedsCalls { get; } = [];

    public int MintReadCalls => EstimateCalls.Count + VaultCalls.Count + NeedsCalls.Count;

    public Task<DdRead<DigiByte.Crypto.DigiDollar.Models.CollateralEstimate>> GetCollateralEstimateAsync(long amountCents, int tier, CancellationToken ct)
    {
        EstimateCalls.Add((amountCents, tier));
        if ((ReadsDown ?? (Down ? MintUnavailable.Unreachable : null)) is { } down) return Task.FromResult(DdRead<DigiByte.Crypto.DigiDollar.Models.CollateralEstimate>.Down(down));
        return Task.FromResult(EstimateFor?.Invoke(amountCents, tier)
            ?? DdRead<DigiByte.Crypto.DigiDollar.Models.CollateralEstimate>.Of(MintFixtures.Estimate(amountCents, tier, Height)));
    }

    public Task<DdRead<VaultsByOwner>> GetVaultsByOwnerAsync(IReadOnlyList<string> ownerKeys, CancellationToken ct)
    {
        VaultCalls.Add(ownerKeys.ToList());
        if ((ReadsDown ?? VaultReadsDown ?? (Down ? MintUnavailable.Unreachable : null)) is { } down) return Task.FromResult(DdRead<VaultsByOwner>.Down(down));
        var map = ownerKeys.ToDictionary(k => k, k => (IReadOnlyList<NodeVault>)(VaultsByKey.TryGetValue(k, out var l) ? l.ToList() : []),
            StringComparer.OrdinalIgnoreCase);
        return Task.FromResult(DdRead<VaultsByOwner>.Of(new VaultsByOwner(Height, map)));
    }

    public Task<DdRead<RedeemNeeds>> GetRedeemNeedsAsync(string txid, int vout, CancellationToken ct)
    {
        NeedsCalls.Add((txid, vout));
        if ((ReadsDown ?? (Down ? MintUnavailable.Unreachable : null)) is { } down) return Task.FromResult(DdRead<RedeemNeeds>.Down(down));
        return Task.FromResult(Needs.TryGetValue((txid, vout), out var n) ? n : DdRead<RedeemNeeds>.Fail("vault_not_found"));
    }
}

/// <summary>Consistent node answers for the mint tests (spec 016).</summary>
internal static class MintFixtures
{
    /// <summary>The mock oracle's base price on regtest: $0.007 per DGB.</summary>
    public const long PriceMicroUsd = 7_000;

    /// <summary>
    /// An estimate that passes <c>CollateralCalculator.CheckQuote</c>: at 100% health the factor is 1.0, the minimum is
    /// principal × ratio / price, and the wallet figure is that plus Core's 1% margin.
    /// </summary>
    public static DigiByte.Crypto.DigiDollar.Models.CollateralEstimate Estimate(long cents, int tier, int height, int health = 300,
        long priceMicroUsd = PriceMicroUsd)
    {
        var lockTier = DigiByte.Crypto.DigiDollar.DigiDollarConsensus.TierByIndex(tier)
                       ?? DigiByte.Crypto.DigiDollar.DigiDollarConsensus.AllTiers[0];
        var required = DigiByte.Crypto.DigiDollar.CollateralCalculator.RequiredSats(cents, lockTier, health, priceMicroUsd);
        var wallet = DigiByte.Crypto.DigiDollar.CollateralCalculator.WithWalletMargin(required);
        return new DigiByte.Crypto.DigiDollar.Models.CollateralEstimate(
            cents, tier, priceMicroUsd, health,
            DigiByte.Crypto.DigiDollar.CollateralCalculator.FactorBps(health),
            DigiByte.Crypto.DigiDollar.CollateralCalculator.EffectiveRatio(lockTier, health), required, wallet, false, null, height);
    }
}
