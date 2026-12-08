using DigiByte.Crypto.Addresses;
using NBitcoin;

namespace DigiByte.Crypto.KeyGeneration;

/// <summary>Which BIP44-style chain a DigiDollar key belongs to.</summary>
public enum DigiDollarChain
{
    /// <summary>External addresses handed out to payers (chain 0).</summary>
    Receive = 0,

    /// <summary>Internal addresses for DigiDollar change (chain 1); hidden from the Receive list.</summary>
    Change = 1,
}

/// <summary>
/// One derived DigiDollar key. The private key stays inside this object (in memory only, never persisted,
/// Constitution I/II) and is exposed only through <see cref="SignKeySpend"/>.
/// </summary>
public sealed class DigiDollarKey
{
    private readonly Key _privateKey;

    internal DigiDollarKey(string path, DigiDollarChain chain, int index, Key privateKey)
    {
        Path = path;
        Chain = chain;
        Index = index;
        _privateKey = privateKey;
        InternalKey = privateKey.PubKey.TaprootInternalKey;
        // BIP341 key-path tweak with no script tree: the key Core puts in the DD output (CreateTapTweak(nullptr)).
        OutputKey = InternalKey.GetTaprootFullPubKey().OutputKey;
    }

    /// <summary>Derivation path, for example <c>m/86'/20'/0'/0/3</c>.</summary>
    public string Path { get; }

    public DigiDollarChain Chain { get; }

    public int Index { get; }

    /// <summary>The BIP86 internal x-only key (before tweaking).</summary>
    public TaprootInternalPubKey InternalKey { get; }

    /// <summary>The tweaked Taproot output key. This is what the DD address encodes and what appears in <c>OP_1 &lt;key&gt;</c>.</summary>
    public TaprootPubKey OutputKey { get; }

    /// <summary>
    /// The untweaked private key, for <c>DigiDollarSigner.SignRedeem</c>, which spends this key's DigiDollar outputs and tweaks
    /// it itself (spec 016). Internal: visible only to the wallet layer, never to the web layer, and never stored or logged.
    /// </summary>
    internal Key PrivateKey => _privateKey;

    /// <summary>
    /// Schnorr key-path signature over a BIP341 sighash, made with the tweaked private key.
    /// </summary>
    public TaprootSignature SignKeySpend(uint256 sighash, TaprootSigHash sigHash = TaprootSigHash.Default)
    {
        var pair = _privateKey.CreateTaprootKeyPair();
        return pair.SignTaprootKeySpend(sighash, sigHash);
    }
}

/// <summary>
/// DigiDollar (DD) key derivation from the user's existing BIP39 seed (research R2).
///
/// Path: <c>m/86'/{coin}'/0'/{chain}/{index}</c> (BIP86 single-key Taproot). The DD address encodes the
/// BIP341 key-path-tweaked output key, and signing uses the tweaked private key, matching DigiByte Core's
/// <c>CreateDigiDollarP2TR</c> (<c>CreateTapTweak(nullptr)</c>).
///
/// Coin type defaults to 20 on mainnet and 1 on testnet; it is an explicit parameter. Testnet matches DigiByte Core;
/// on mainnet Core uses 0 (<see cref="CoreMainnetCoinType"/>), so the restore scan checks that path too. Both checked
/// against Core-generated vectors (specs/001 T002, research R2).
/// </summary>
public sealed class DigiDollarKeyDerivation
{
    private const int Purpose = 86;
    private const int MainnetCoinType = 20;
    private const int TestnetCoinType = 1;

    private readonly ExtKey _master;
    private readonly string _network;
    private readonly int _coinType;

    // Derivations kept, since each is elliptic-curve math that is slow in the browser and the vault list, mints and redeems ask for
    // the same keys again and again. From the master a key took five steps, three of them hardened; from the kept chain key it is
    // one. Nothing here is more secret than the master key this instance already holds, and none of it is stored.
    private readonly object _lock = new();
    private readonly Dictionary<int, DigiDollarKeyDerivation> _siblings;
    private readonly Dictionary<DigiDollarChain, ExtKey> _chainKeys = new();
    private readonly Dictionary<(DigiDollarChain Chain, int Index), DigiDollarKey> _keys = new();
    private ExtKey? _account;

    public DigiDollarKeyDerivation(Mnemonic mnemonic, string passphrase = "", string network = "mainnet", int? coinType = null)
        : this(RequireMnemonic(mnemonic).DeriveExtKey(passphrase), network, coinType)
    {
    }

    /// <summary>From an already-derived master key (for example the one an unlocked wallet session holds).</summary>
    public DigiDollarKeyDerivation(ExtKey master, string network = "mainnet", int? coinType = null)
    {
        ArgumentNullException.ThrowIfNull(master);
        _network = network switch
        {
            "mainnet" or "testnet" => network,
            _ => throw new ArgumentException("DigiDollar supports 'mainnet' and 'testnet' only.", nameof(network)),
        };
        _coinType = coinType ?? (_network == "mainnet" ? MainnetCoinType : TestnetCoinType);
        _master = master;
        _siblings = new() { [_coinType] = this };
    }

    // A sibling on another coin type, sharing this family's list so each coin type's keys are derived once.
    private DigiDollarKeyDerivation(ExtKey master, string network, int coinType, Dictionary<int, DigiDollarKeyDerivation> siblings)
    {
        _master = master;
        _network = network;
        _coinType = coinType;
        _siblings = siblings;
    }

    private static Mnemonic RequireMnemonic(Mnemonic mnemonic)
    {
        ArgumentNullException.ThrowIfNull(mnemonic);
        return mnemonic;
    }

    /// <summary>
    /// Secret-derived bytes used only as input key material for the DigiDollar storage key (HKDF); never stored or sent.
    /// </summary>
    public byte[] StorageKeyMaterial() => _master.ToBytes();

    /// <summary>Network this derivation encodes addresses for ("mainnet" or "testnet").</summary>
    public string Network => _network;

    /// <summary>
    /// The coin type DigiByte Core's descriptor wallet uses for DigiDollar on mainnet: <c>tr(xprv/86h/0h/0h/…)</c>, inherited
    /// from Bitcoin Core (<c>src/wallet/scriptpubkeyman.cpp</c>). This wallet uses 20 there, so the same seed holds DD at
    /// different keys in each; the restore scan also checks this path. On test chains both use 1.
    /// </summary>
    public const int CoreMainnetCoinType = 0;

    /// <summary>The coin type in <c>m/86'/{coin}'/…</c> this derivation uses.</summary>
    public int CoinType => _coinType;

    /// <summary>The same seed and network on another coin type (for example <see cref="CoreMainnetCoinType"/>).</summary>
    public DigiDollarKeyDerivation WithCoinType(int coinType)
    {
        if (coinType == _coinType) return this;
        ArgumentOutOfRangeException.ThrowIfNegative(coinType);
        lock (_siblings)
        {
            if (!_siblings.TryGetValue(coinType, out var sibling))
                _siblings[coinType] = sibling = new DigiDollarKeyDerivation(_master, _network, coinType, _siblings);
            return sibling;
        }
    }

    /// <summary>The account key at <c>m/86'/{coin}'/0'</c>, derived once.</summary>
    private ExtKey Account()
    {
        lock (_lock)
            if (_account is not null) return _account;
        var derived = _master.Derive(new KeyPath($"m/{Purpose}'/{_coinType}'/0'"));
        lock (_lock) _account = derived;
        return derived;
    }

    /// <summary>The chain key at <c>m/86'/{coin}'/0'/{chain}</c>, derived once.</summary>
    private ExtKey ChainKey(DigiDollarChain chain)
    {
        lock (_lock)
            if (_chainKeys.TryGetValue(chain, out var known)) return known;
        var derived = Account().Derive((uint)chain);
        lock (_lock) _chainKeys[chain] = derived;
        return derived;
    }

    /// <summary>Derive the key at <c>m/86'/{coin}'/0'/{chain}/{index}</c>.</summary>
    public DigiDollarKey Derive(DigiDollarChain chain, int index)
    {
        if (!Enum.IsDefined(chain))
            throw new ArgumentOutOfRangeException(nameof(chain));
        if (index < 0)
            throw new ArgumentOutOfRangeException(nameof(index), "Index must be non-negative.");

        lock (_lock)
            if (_keys.TryGetValue((chain, index), out var known)) return known;
        var path = $"m/{Purpose}'/{_coinType}'/0'/{(int)chain}/{index}";
        var key = new DigiDollarKey(path, chain, index, ChainKey(chain).Derive((uint)index).PrivateKey);
        lock (_lock) _keys[(chain, index)] = key;
        return key;
    }

    /// <summary>
    /// The UNTWEAKED owner key for a DigiDollar vault at external index <paramref name="index"/> (spec 015, FR-010a):
    /// the private key at <c>m/86'/{coin}'/0'/0/{index}</c> before the BIP341 tweak, and its 32-byte x-only public key.
    /// This is the key Core puts in the collateral leaves and signs the Normal leaf with. Its BIP86 tweak is the receive
    /// key <see cref="Derive"/> returns for the same index. Coin types: 20 or 0 on mainnet, 1 on testnet.
    /// Choosing the index and counting it toward the unused-address limit is spec 016's job.
    /// </summary>
    internal (Key UntweakedPrivate, byte[] OwnerXOnly) DeriveOwnerKey(int index)
    {
        if (index < 0)
            throw new ArgumentOutOfRangeException(nameof(index), "Index must be non-negative.");
        var allowed = _network == "mainnet" ? _coinType is MainnetCoinType or CoreMainnetCoinType : _coinType == TestnetCoinType;
        if (!allowed)
            throw new InvalidOperationException($"Coin type {_coinType} is not a DigiDollar coin type on {_network}.");

        var key = ChainKey(DigiDollarChain.Receive).Derive((uint)index).PrivateKey;
        return (key, key.PubKey.TaprootInternalKey.ToBytes());
    }

    /// <summary>
    /// The DigiDollar account public key at <c>m/86'/{coin}'/0'</c> (specs/035). A merchant gives this to DigiPay, which
    /// derives the same receive addresses as <see cref="Derive"/> from it with <see cref="DigiDollarAccountKey"/>. It can't spend.
    /// </summary>
    public ExtPubKey GetAccountExtPubKey() => Account().Neuter();

    /// <summary>The DD address (Base58Check of the tweaked output key) for a derived key on this network.</summary>
    public string GetAddress(DigiDollarKey key)
    {
        ArgumentNullException.ThrowIfNull(key);
        return DigiDollarAddressValidator.Encode(key.OutputKey, _network);
    }
}
