using DigiByte.Crypto.Addresses;
using DigiByte.Crypto.KeyGeneration;
using NBitcoin;

namespace DigiByte.Crypto.Tests;

/// <summary>
/// T009: DigiDollar key derivation. DD keys live on the BIP86 Taproot path
/// m/86'/{coin}'/0'/{chain}/{index}; the DD address encodes the BIP341 key-path-tweaked OUTPUT key
/// (no script tree), exactly like Core's CreateDigiDollarP2TR (research R2).
/// </summary>
public class DigiDollarKeyDerivationTests
{
    // Official BIP86 test mnemonic and vectors (https://github.com/bitcoin/bips/blob/master/bip-0086.mediawiki).
    private const string Bip86Mnemonic =
        "abandon abandon abandon abandon abandon abandon abandon abandon abandon abandon abandon about";

    private static Mnemonic Words(string w = Bip86Mnemonic) => new(w, Wordlist.English);

    private static string Hex(byte[] b) => Convert.ToHexString(b).ToLowerInvariant();

    // The BIP86 vectors use coin type 0, so the coin type must be an explicit parameter.
    [Theory]
    [InlineData(DigiDollarChain.Receive, 0,
        "cc8a4bc64d897bddc5fbc2f670f7a8ba0b386779106cf1223c6fc5d7cd6fc115",
        "a60869f0dbcf1dc659c9cecbaf8050135ea9e8cdc487053f1dc6880949dc684c")]
    [InlineData(DigiDollarChain.Receive, 1,
        "83dfe85a3151d2517290da461fe2815591ef69f2b18a2ce63f01697a8b313145",
        "a82f29944d65b86ae6b5e5cc75e294ead6c59391a1edc5e016e3498c67fc7bbb")]
    [InlineData(DigiDollarChain.Change, 0,
        "399f1b2f4393f29a18c937859c5dd8a77350103157eb880f02e8c08214277cef",
        "882d74e5d0572d5a816cef0041a96b6c1de832f6f9676d9605c44d5e9a97d3dc")]
    public void Matches_Official_Bip86_Vectors(DigiDollarChain chain, int index, string internalKeyHex, string outputKeyHex)
    {
        var dd = new DigiDollarKeyDerivation(Words(), network: "mainnet", coinType: 0);

        var key = dd.Derive(chain, index);

        Assert.Equal(internalKeyHex, Hex(key.InternalKey.ToBytes()));
        Assert.Equal(outputKeyHex, Hex(key.OutputKey.ToBytes()));
    }

    [Fact]
    public void Mainnet_DefaultCoinType_Is20()
    {
        var dd = new DigiDollarKeyDerivation(Words(), network: "mainnet");
        Assert.Equal("m/86'/20'/0'/0/0", dd.Derive(DigiDollarChain.Receive, 0).Path);
        Assert.Equal("m/86'/20'/0'/1/3", dd.Derive(DigiDollarChain.Change, 3).Path);
    }

    [Fact]
    public void Testnet_DefaultCoinType_FollowsCoreConvention_1()
    {
        // Open decision R2/T002: Core descriptor wallets use coin type 1 on testnet. Confirm against a
        // Core-generated testnet26 vector before shipping; the coin type stays an explicit parameter.
        var dd = new DigiDollarKeyDerivation(Words(), network: "testnet");
        Assert.Equal("m/86'/1'/0'/0/0", dd.Derive(DigiDollarChain.Receive, 0).Path);
    }

    [Fact]
    public void Address_EncodesTheTweakedOutputKey_AndValidates()
    {
        var dd = new DigiDollarKeyDerivation(Words(), network: "testnet");
        var key = dd.Derive(DigiDollarChain.Receive, 0);

        var address = dd.GetAddress(key);

        Assert.StartsWith("TD", address);
        Assert.True(DigiDollarAddressValidator.IsValid(address, "testnet"));
        Assert.True(DigiDollarAddressValidator.TryDecode(address, "testnet", out _, out var decoded));
        Assert.Equal(key.OutputKey.ToBytes(), decoded);
        Assert.NotEqual(key.InternalKey.ToBytes(), decoded); // the address is the OUTPUT key, not the internal key
    }

    [Fact]
    public void MainnetAddress_StartsWithDD()
    {
        var dd = new DigiDollarKeyDerivation(Words(), network: "mainnet");
        Assert.StartsWith("DD", dd.GetAddress(dd.Derive(DigiDollarChain.Receive, 0)));
    }

    [Fact]
    public void Signing_WithDerivedKey_VerifiesAgainstTheOutputKey()
    {
        var dd = new DigiDollarKeyDerivation(Words(), network: "testnet");
        var key = dd.Derive(DigiDollarChain.Change, 2);
        var hash = new uint256("1111111111111111111111111111111111111111111111111111111111111111");

        var sig = key.SignKeySpend(hash);

        Assert.True(key.OutputKey.VerifySignature(hash, sig.SchnorrSignature));
    }

    [Fact]
    public void Derivation_IsDeterministic_AndIndexesAreDistinct()
    {
        var a = new DigiDollarKeyDerivation(Words(), network: "mainnet");
        var b = new DigiDollarKeyDerivation(Words(), network: "mainnet");

        Assert.Equal(a.Derive(DigiDollarChain.Receive, 5).OutputKey, b.Derive(DigiDollarChain.Receive, 5).OutputKey);
        Assert.NotEqual(a.Derive(DigiDollarChain.Receive, 0).OutputKey, a.Derive(DigiDollarChain.Receive, 1).OutputKey);
        Assert.NotEqual(a.Derive(DigiDollarChain.Receive, 0).OutputKey, a.Derive(DigiDollarChain.Change, 0).OutputKey);
    }

    [Fact]
    public void Passphrase_ChangesTheKeys()
    {
        var plain = new DigiDollarKeyDerivation(Words(), network: "mainnet");
        var salted = new DigiDollarKeyDerivation(Words(), passphrase: "salt", network: "mainnet");

        Assert.NotEqual(plain.Derive(DigiDollarChain.Receive, 0).OutputKey, salted.Derive(DigiDollarChain.Receive, 0).OutputKey);
    }

    [Fact]
    public void DifferentNetworks_UseDifferentCoinTypes_SoDifferentKeys()
    {
        var main = new DigiDollarKeyDerivation(Words(), network: "mainnet");
        var test = new DigiDollarKeyDerivation(Words(), network: "testnet");

        Assert.NotEqual(main.Derive(DigiDollarChain.Receive, 0).OutputKey, test.Derive(DigiDollarChain.Receive, 0).OutputKey);
    }

    // ---------- negative paths (Constitution III) ----------

    [Fact]
    public void Rejects_NullMnemonic() =>
        Assert.Throws<ArgumentNullException>(() => new DigiDollarKeyDerivation((Mnemonic)null!, network: "mainnet"));

    [Fact]
    public void Rejects_NullMasterKey() =>
        Assert.Throws<ArgumentNullException>(() => new DigiDollarKeyDerivation((ExtKey)null!, network: "mainnet"));

    [Fact]
    public void FromMasterKey_DerivesTheSameKeysAsFromTheMnemonic()
    {
        var mnemonic = Words();
        var fromMnemonic = new DigiDollarKeyDerivation(mnemonic, network: "testnet");
        var fromMaster = new DigiDollarKeyDerivation(mnemonic.DeriveExtKey(), network: "testnet");

        Assert.Equal(
            fromMnemonic.Derive(DigiDollarChain.Receive, 3).OutputKey,
            fromMaster.Derive(DigiDollarChain.Receive, 3).OutputKey);
        Assert.Equal(fromMnemonic.StorageKeyMaterial(), fromMaster.StorageKeyMaterial());
    }

    [Fact]
    public void StorageKeyMaterial_DiffersPerSeed()
    {
        var a = new DigiDollarKeyDerivation(Words(), network: "mainnet");
        var b = new DigiDollarKeyDerivation(Words(), passphrase: "x", network: "mainnet");
        Assert.NotEqual(a.StorageKeyMaterial(), b.StorageKeyMaterial());
    }

    [Theory]
    [InlineData("regtest")]
    [InlineData("signet")]
    [InlineData("")]
    [InlineData(null)]
    public void Rejects_UnsupportedNetwork(string? network) =>
        Assert.Throws<ArgumentException>(() => new DigiDollarKeyDerivation(Words(), network: network!));

    [Theory]
    [InlineData(-1)]
    [InlineData(int.MinValue)]
    public void Rejects_NegativeIndex(int index)
    {
        var dd = new DigiDollarKeyDerivation(Words(), network: "mainnet");
        Assert.Throws<ArgumentOutOfRangeException>(() => dd.Derive(DigiDollarChain.Receive, index));
    }

    [Fact]
    public void Rejects_UndefinedChain()
    {
        var dd = new DigiDollarKeyDerivation(Words(), network: "mainnet");
        Assert.Throws<ArgumentOutOfRangeException>(() => dd.Derive((DigiDollarChain)7, 0));
    }

    // ---------- spec 015 T007: untweaked owner key ----------

    [Theory]
    // BIP86's own vector (Core's mainnet coin type 0): internal key, then the tweaked receive key Core derives.
    [InlineData("mainnet", 0, 0, "cc8a4bc64d897bddc5fbc2f670f7a8ba0b386779106cf1223c6fc5d7cd6fc115", "a60869f0dbcf1dc659c9cecbaf8050135ea9e8cdc487053f1dc6880949dc684c")]
    [InlineData("mainnet", 0, 1, null, "a82f29944d65b86ae6b5e5cc75e294ead6c59391a1edc5e016e3498c67fc7bbb")]
    [InlineData("mainnet", 20, 0, null, "c658b546f759d43b3472685c282f6024ab34109550cb8e7a23fd665bd19cd5d1")]
    [InlineData("mainnet", 20, 1, null, "1d06e2bb670bee35f80a46a719e395b2a4522b6b7661ea83d62477f1cffb6d64")]
    [InlineData("testnet", 1, 1, null, "2befa14431d4cb71889ea1df7a7eaa2f1d8b9107e60b01564e15dabe5c0dfd32")]
    public void OwnerKey_IsTheUntweakedKey_WhoseBip86TweakIsTheReceiveKey(string network, int coinType, int index, string? expectedInternal, string expectedOutput)
    {
        var dd = new DigiDollarKeyDerivation(Words(), network: network, coinType: coinType);

        var (priv, owner) = dd.DeriveOwnerKey(index);

        Assert.Equal(32, owner.Length);
        if (expectedInternal is not null) Assert.Equal(expectedInternal, Hex(owner));
        Assert.Equal(owner, priv.PubKey.TaprootInternalKey.ToBytes());
        var tweaked = new TaprootInternalPubKey(owner).GetTaprootFullPubKey().OutputKey.ToBytes();
        Assert.Equal(expectedOutput, Hex(tweaked));
        Assert.Equal(Hex(dd.Derive(DigiDollarChain.Receive, index).OutputKey.ToBytes()), Hex(tweaked));
        Assert.NotEqual(Hex(owner), Hex(tweaked));
    }

    [Theory]
    [InlineData("mainnet", 1)]
    [InlineData("mainnet", 44)]
    [InlineData("testnet", 20)]
    [InlineData("testnet", 0)]
    public void OwnerKey_RefusesACoinTypeThatIsWrongForTheNetwork(string network, int coinType)
    {
        var dd = new DigiDollarKeyDerivation(Words(), network: network, coinType: coinType);
        Assert.Throws<InvalidOperationException>(() => dd.DeriveOwnerKey(0));
    }

    [Theory]
    [InlineData("mainnet", DigiDollarChain.Receive, 0)]
    [InlineData("testnet", DigiDollarChain.Change, 7)]
    public void PrivateKey_IsTheUntweakedKeyBehindTheAddress_AndTheOwnerKeyForTheSameIndex(string network, DigiDollarChain chain, int index)
    {
        // Spec 016: the redeem signer needs the untweaked key of each DigiDollar input; it applies the BIP341 tweak itself.
        var dd = new DigiDollarKeyDerivation(Words(), network: network);
        var key = dd.Derive(chain, index);

        Assert.Equal(Hex(key.InternalKey.ToBytes()), Hex(key.PrivateKey.PubKey.TaprootInternalKey.ToBytes()));
        Assert.Equal(Hex(key.OutputKey.ToBytes()),
            Hex(key.PrivateKey.PubKey.TaprootInternalKey.GetTaprootFullPubKey().OutputKey.ToBytes()));
        if (chain == DigiDollarChain.Receive)
            Assert.Equal(Hex(dd.DeriveOwnerKey(index).OwnerXOnly), Hex(key.PrivateKey.PubKey.TaprootInternalKey.ToBytes()));
    }

    [Fact]
    public void OwnerKey_RefusesANegativeIndex()
    {
        var dd = new DigiDollarKeyDerivation(Words(), network: "mainnet");
        Assert.Throws<ArgumentOutOfRangeException>(() => dd.DeriveOwnerKey(-1));
    }

    [Fact]
    public void OwnerKey_RefusesAWrongNetwork() =>
        Assert.Throws<ArgumentException>(() => new DigiDollarKeyDerivation(Words(), network: "regtest").DeriveOwnerKey(0));

    [Fact]
    public void OwnerKey_DiffersBetweenNetworks()
    {
        var main = new DigiDollarKeyDerivation(Words(), network: "mainnet").DeriveOwnerKey(0).OwnerXOnly;
        var test = new DigiDollarKeyDerivation(Words(), network: "testnet").DeriveOwnerKey(0).OwnerXOnly;
        Assert.NotEqual(Hex(main), Hex(test));
    }
    // ─── Kept derivations: the same keys as the full path, in any order and from any sibling ───

    [Fact]
    public void KeptKeys_MatchTheFullPath_ForEveryChainIndexAndCoinType()
    {
        var master = Words().DeriveExtKey();
        var dd = new DigiDollarKeyDerivation(master, network: "mainnet");
        foreach (var round in new[] { 1, 2 })
            foreach (var coin in new[] { 20, 0, 20 })
                foreach (var (chain, index) in new[] { (DigiDollarChain.Change, 5), (DigiDollarChain.Receive, 5), (DigiDollarChain.Receive, 0) })
                {
                    var expected = master.Derive(new KeyPath($"m/86'/{coin}'/0'/{(int)chain}/{index}")).PrivateKey;
                    var key = dd.WithCoinType(coin).Derive(chain, index);
                    Assert.Equal(Hex(expected.ToBytes()), Hex(key.PrivateKey.ToBytes()));
                    Assert.Equal($"m/86'/{coin}'/0'/{(int)chain}/{index}", key.Path);
                    if (chain == DigiDollarChain.Receive)
                        Assert.Equal(Hex(expected.PubKey.TaprootInternalKey.ToBytes()), Hex(dd.WithCoinType(coin).DeriveOwnerKey(index).OwnerXOnly));
                }
    }

    [Fact]
    public void Siblings_AreKept_AndShareOneFamily()
    {
        var dd = new DigiDollarKeyDerivation(Words(), network: "mainnet");
        var core = dd.WithCoinType(DigiDollarKeyDerivation.CoreMainnetCoinType);

        Assert.Same(core, dd.WithCoinType(DigiDollarKeyDerivation.CoreMainnetCoinType));
        Assert.Same(dd, core.WithCoinType(20));
        Assert.Same(dd.Derive(DigiDollarChain.Receive, 3), dd.Derive(DigiDollarChain.Receive, 3));
    }

    [Fact]
    public void AccountKey_IsTheSameAfterKeysWereKept()
    {
        var master = Words().DeriveExtKey();
        var dd = new DigiDollarKeyDerivation(master, network: "testnet");
        _ = dd.Derive(DigiDollarChain.Change, 2);

        Assert.Equal(master.Derive(new KeyPath("m/86'/1'/0'")).Neuter().ToString(NBitcoin.Network.TestNet),
            dd.GetAccountExtPubKey().ToString(NBitcoin.Network.TestNet));
    }
}
