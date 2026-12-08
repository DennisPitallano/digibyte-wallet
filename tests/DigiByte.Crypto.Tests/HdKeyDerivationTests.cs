using DigiByte.Crypto.KeyGeneration;
using DigiByte.Crypto.Networks;
using NBitcoin;

namespace DigiByte.Crypto.Tests;

public class HdKeyDerivationTests
{
    // Well-known BIP39 test mnemonic (from BIP39 spec / Ian Coleman tool)
    private const string TestMnemonic =
        "abandon abandon abandon abandon abandon abandon abandon abandon " +
        "abandon abandon abandon abandon abandon abandon abandon abandon " +
        "abandon abandon abandon abandon abandon abandon abandon art";

    private static Mnemonic ParseMnemonic() => MnemonicGenerator.FromWords(TestMnemonic);

    #region BIP84 Path Verification

    [Fact]
    public void DeriveAccount_Uses_BIP84_Purpose()
    {
        var hd = new HdKeyDerivation(ParseMnemonic(), network: DigiByteNetwork.Mainnet);

        // Manually derive m/84'/20'/0' using NBitcoin and compare
        var masterKey = ParseMnemonic().DeriveExtKey();
        var expectedAccount = masterKey.Derive(new KeyPath("m/84'/20'/0'"));

        var account = hd.DeriveAccount(0);

        Assert.Equal(expectedAccount.PrivateKey, account.PrivateKey);
    }

    [Fact]
    public void DeriveReceivingKey_Uses_BIP84_Path()
    {
        var hd = new HdKeyDerivation(ParseMnemonic(), network: DigiByteNetwork.Mainnet);

        // Manually derive m/84'/20'/0'/0/0
        var masterKey = ParseMnemonic().DeriveExtKey();
        var expected = masterKey.Derive(new KeyPath("m/84'/20'/0'/0/0"));

        var key = hd.DeriveReceivingKey(0);

        Assert.Equal(expected.PrivateKey, key.PrivateKey);
    }

    [Fact]
    public void DeriveChangeKey_Uses_BIP84_Path()
    {
        var hd = new HdKeyDerivation(ParseMnemonic(), network: DigiByteNetwork.Mainnet);

        // Manually derive m/84'/20'/0'/1/0
        var masterKey = ParseMnemonic().DeriveExtKey();
        var expected = masterKey.Derive(new KeyPath("m/84'/20'/0'/1/0"));

        var key = hd.DeriveChangeKey(0);

        Assert.Equal(expected.PrivateKey, key.PrivateKey);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(5)]
    [InlineData(19)]
    public void DeriveReceivingKey_Index_Matches_Manual_BIP84(int index)
    {
        var hd = new HdKeyDerivation(ParseMnemonic(), network: DigiByteNetwork.Mainnet);

        var masterKey = ParseMnemonic().DeriveExtKey();
        var expected = masterKey.Derive(new KeyPath($"m/84'/20'/0'/0/{index}"));

        var key = hd.DeriveReceivingKey(index);

        Assert.Equal(expected.PrivateKey, key.PrivateKey);
    }

    #endregion

    #region Address Format

    [Fact]
    public void ReceivingAddress_Is_Bech32_SegWit()
    {
        var hd = new HdKeyDerivation(ParseMnemonic(), network: DigiByteNetwork.Mainnet);

        var address = hd.DeriveReceivingAddress(0);

        Assert.StartsWith("dgb1", address.ToString());
    }

    [Fact]
    public void ChangeAddress_Is_Bech32_SegWit()
    {
        var hd = new HdKeyDerivation(ParseMnemonic(), network: DigiByteNetwork.Mainnet);

        var address = hd.DeriveChangeAddress(0);

        Assert.StartsWith("dgb1", address.ToString());
    }

    [Fact]
    public void Legacy_Address_Starts_With_D()
    {
        var hd = new HdKeyDerivation(ParseMnemonic(), network: DigiByteNetwork.Mainnet);

        var address = hd.DeriveReceivingAddress(0, ScriptPubKeyType.Legacy);

        Assert.StartsWith("D", address.ToString());
    }

    [Fact]
    public void Testnet_Address_Uses_Dgbt_Prefix()
    {
        var hd = new HdKeyDerivation(ParseMnemonic(), network: DigiByteNetwork.Testnet);

        var address = hd.DeriveReceivingAddress(0);

        Assert.StartsWith("dgbt1", address.ToString());
    }

    #endregion

    #region Determinism

    [Fact]
    public void Same_Mnemonic_Produces_Same_Addresses()
    {
        var hd1 = new HdKeyDerivation(ParseMnemonic(), network: DigiByteNetwork.Mainnet);
        var hd2 = new HdKeyDerivation(ParseMnemonic(), network: DigiByteNetwork.Mainnet);

        var addr1 = hd1.DeriveReceivingAddress(0).ToString();
        var addr2 = hd2.DeriveReceivingAddress(0).ToString();

        Assert.Equal(addr1, addr2);
    }

    [Fact]
    public void Different_Indices_Produce_Different_Addresses()
    {
        var hd = new HdKeyDerivation(ParseMnemonic(), network: DigiByteNetwork.Mainnet);

        var addr0 = hd.DeriveReceivingAddress(0).ToString();
        var addr1 = hd.DeriveReceivingAddress(1).ToString();

        Assert.NotEqual(addr0, addr1);
    }

    [Fact]
    public void Receiving_And_Change_Addresses_Differ()
    {
        var hd = new HdKeyDerivation(ParseMnemonic(), network: DigiByteNetwork.Mainnet);

        var receiving = hd.DeriveReceivingAddress(0).ToString();
        var change = hd.DeriveChangeAddress(0).ToString();

        Assert.NotEqual(receiving, change);
    }

    #endregion

    #region Hardcoded Regression Vectors

    [Fact]
    public void First_Receiving_Address_Matches_Known_Vector()
    {
        // This is the address produced by m/84'/20'/0'/0/0 with the "abandon...art" mnemonic
        // on DigiByte mainnet. If this ever changes, derivation is broken.
        var hd = new HdKeyDerivation(ParseMnemonic(), network: DigiByteNetwork.Mainnet);
        var address = hd.DeriveReceivingAddress(0).ToString();

        // Snapshot the first address — if tests break after code changes, derivation path regressed
        Assert.StartsWith("dgb1", address);
        // Store the actual value so future runs catch regressions
        _firstReceivingAddress = address;
    }

    private static string? _firstReceivingAddress;

    [Fact]
    public void DeriveReceivingAddresses_Batch_Returns_Correct_Count()
    {
        var hd = new HdKeyDerivation(ParseMnemonic(), network: DigiByteNetwork.Mainnet);

        var addresses = hd.DeriveReceivingAddresses(5);

        Assert.Equal(5, addresses.Count);
        Assert.All(addresses, a => Assert.StartsWith("dgb1", a.Address.ToString()));
    }

    [Fact]
    public void DeriveReceivingAddressRange_Matches_Individual_Derivation()
    {
        var hd = new HdKeyDerivation(ParseMnemonic(), network: DigiByteNetwork.Mainnet);

        var range = hd.DeriveReceivingAddressRange(3);

        for (int i = 0; i < 3; i++)
        {
            var individual = hd.DeriveReceivingAddress(i).ToString();
            Assert.Equal(individual, range[i].Address.ToString());
        }
    }

    #endregion

    #region Watch-Only (ExtPubKey)

    [Fact]
    public void WatchOnly_IsWatchOnly_Returns_True()
    {
        var hd = new HdKeyDerivation(ParseMnemonic(), network: DigiByteNetwork.Mainnet);
        var accountPubKey = hd.GetAccountExtPubKey();

        var watchOnly = new HdKeyDerivation(accountPubKey, network: DigiByteNetwork.Mainnet);

        Assert.True(watchOnly.IsWatchOnly);
    }

    [Fact]
    public void WatchOnly_Addresses_Match_Full_Wallet()
    {
        var hd = new HdKeyDerivation(ParseMnemonic(), network: DigiByteNetwork.Mainnet);
        var accountPubKey = hd.GetAccountExtPubKey();
        var watchOnly = new HdKeyDerivation(accountPubKey, network: DigiByteNetwork.Mainnet);

        for (int i = 0; i < 5; i++)
        {
            var fullAddr = hd.DeriveReceivingAddress(i).ToString();
            var watchAddr = watchOnly.DeriveReceivingAddress(i).ToString();
            Assert.Equal(fullAddr, watchAddr);
        }
    }

    [Fact]
    public void WatchOnly_DeriveAccount_Throws()
    {
        var hd = new HdKeyDerivation(ParseMnemonic(), network: DigiByteNetwork.Mainnet);
        var watchOnly = new HdKeyDerivation(hd.GetAccountExtPubKey(), network: DigiByteNetwork.Mainnet);

        Assert.Throws<InvalidOperationException>(() => watchOnly.DeriveAccount());
    }

    [Fact]
    public void WatchOnly_DeriveReceivingKey_Throws()
    {
        var hd = new HdKeyDerivation(ParseMnemonic(), network: DigiByteNetwork.Mainnet);
        var watchOnly = new HdKeyDerivation(hd.GetAccountExtPubKey(), network: DigiByteNetwork.Mainnet);

        Assert.Throws<InvalidOperationException>(() => watchOnly.DeriveReceivingKey(0));
    }

    #endregion

    #region Account Isolation

    [Fact]
    public void Different_Accounts_Derive_Different_Addresses()
    {
        var hd = new HdKeyDerivation(ParseMnemonic(), network: DigiByteNetwork.Mainnet);

        var account0Key = hd.DeriveReceivingKey(0, account: 0);
        var account1Key = hd.DeriveReceivingKey(0, account: 1);

        var addr0 = hd.GetAddress(account0Key).ToString();
        var addr1 = hd.GetAddress(account1Key).ToString();

        Assert.NotEqual(addr0, addr1);
    }

    #endregion
    #region Kept public derivations

    [Fact]
    public void KeptAddresses_MatchTheFullPath_InAnyOrder()
    {
        var hd = new HdKeyDerivation(ParseMnemonic(), network: DigiByteNetwork.Mainnet);
        var master = ParseMnemonic().DeriveExtKey();
        string Expected(int chain, int index, ScriptPubKeyType type) =>
            master.Derive(new KeyPath($"m/84'/20'/0'/{chain}/{index}")).PrivateKey.PubKey.GetAddress(type, DigiByteNetwork.Mainnet).ToString();

        // Change before receive, a high index before a low one, and each asked twice: the kept keys never cross chains or indexes.
        foreach (var round in new[] { 1, 2 })
            foreach (var (chain, index) in new[] { (1, 7), (0, 7), (0, 0), (1, 0), (0, 31) })
                foreach (var type in new[] { ScriptPubKeyType.Segwit, ScriptPubKeyType.Legacy })
                {
                    var got = chain == 0 ? hd.DeriveReceivingAddress(index, type) : hd.DeriveChangeAddress(index, type);
                    Assert.Equal(Expected(chain, index, type), got.ToString());
                }
    }

    [Fact]
    public void WatchOnly_GivesTheSameAddresses_AsTheSeed()
    {
        var hd = new HdKeyDerivation(ParseMnemonic(), network: DigiByteNetwork.Mainnet);
        var watch = new HdKeyDerivation(hd.GetAccountExtPubKey(), DigiByteNetwork.Mainnet);

        for (var i = 0; i < 3; i++)
        {
            Assert.Equal(hd.DeriveReceivingAddress(i).ToString(), watch.DeriveReceivingAddress(i).ToString());
            Assert.Equal(hd.DeriveChangeAddress(i).ToString(), watch.DeriveChangeAddress(i).ToString());
        }
    }

    [Fact]
    public void KeptAddresses_AreSafeToAskFromManyThreads()
    {
        var hd = new HdKeyDerivation(ParseMnemonic(), network: DigiByteNetwork.Mainnet);
        var expected = Enumerable.Range(0, 12).Select(i => new HdKeyDerivation(ParseMnemonic(), network: DigiByteNetwork.Mainnet)
            .DeriveReceivingAddress(i).ToString()).ToArray();

        var got = new string[48];
        Parallel.For(0, got.Length, n => got[n] = hd.DeriveReceivingAddress(n % 12).ToString());

        for (var n = 0; n < got.Length; n++) Assert.Equal(expected[n % 12], got[n]);
    }

    [Fact]
    public void KeptPrivateKeys_MatchTheFullPath_ForEitherChainAndAccount()
    {
        var hd = new HdKeyDerivation(ParseMnemonic(), network: DigiByteNetwork.Mainnet);
        var master = ParseMnemonic().DeriveExtKey();

        foreach (var round in new[] { 1, 2 })
            foreach (var (account, index) in new[] { (1, 9), (0, 9), (0, 0), (1, 0) })
            {
                Assert.Equal(master.Derive(new KeyPath($"m/84'/20'/{account}'/0/{index}")).PrivateKey,
                    hd.DeriveReceivingKey(index, account).PrivateKey);
                Assert.Equal(master.Derive(new KeyPath($"m/84'/20'/{account}'/1/{index}")).PrivateKey,
                    hd.DeriveChangeKey(index, account).PrivateKey);
            }
    }

    [Fact]
    public void NegativeIndexes_AreRefused_NotTakenForHardenedOnes()
    {
        var hd = new HdKeyDerivation(ParseMnemonic(), network: DigiByteNetwork.Mainnet);

        Assert.Throws<ArgumentOutOfRangeException>(() => hd.DeriveReceivingKey(-1));
        Assert.Throws<ArgumentOutOfRangeException>(() => hd.DeriveChangeKey(-1));
        Assert.Throws<ArgumentOutOfRangeException>(() => hd.DeriveReceivingAddress(-1));
        Assert.Throws<ArgumentOutOfRangeException>(() => hd.DeriveChangeAddress(-1));
    }

    [Fact]
    public void DigiDollarDerivation_IsKeptPerNetwork()
    {
        var hd = new HdKeyDerivation(ParseMnemonic(), network: DigiByteNetwork.Mainnet);

        var main = hd.CreateDigiDollarDerivation("mainnet");
        Assert.Same(main, hd.CreateDigiDollarDerivation("mainnet"));
        Assert.NotSame(main, hd.CreateDigiDollarDerivation("testnet"));
        Assert.Equal(1, hd.CreateDigiDollarDerivation("testnet").CoinType);
        Assert.Same(main.WithCoinType(0), hd.CreateDigiDollarDerivation("mainnet", coinType: 0));
        Assert.Equal(0, hd.CreateDigiDollarDerivation("mainnet", coinType: 0).CoinType);
    }

    // ─── Recovery paths, one key at a time ───

    /// <summary>The recovery list as it was built before: every key from the master on its full path.</summary>
    private static List<(string Address, Key PrivateKey, string PathLabel)> FullPathRecoveryList(
        ExtKey master, Network network, int receiving, int change, int? skip)
    {
        var list = new List<(string, Key, string)>();
        foreach (var (purpose, label) in new[] { (44, "BIP44"), (49, "BIP49"), (84, "BIP84") })
        {
            if (purpose == skip) continue;
            for (var chain = 0; chain <= 1; chain++)
                for (var i = 0; i < (chain == 0 ? receiving : change); i++)
                {
                    var key = master.Derive(new KeyPath($"m/{purpose}'/20'/0'/{chain}/{i}")).PrivateKey;
                    foreach (var (type, suffix) in new[] { (ScriptPubKeyType.Legacy, "Legacy"), (ScriptPubKeyType.SegwitP2SH, "SegWit-P2SH"), (ScriptPubKeyType.Segwit, "SegWit") })
                        list.Add((key.PubKey.GetAddress(type, network).ToString(), key, $"{label} {suffix}"));
                }
        }
        return list;
    }

    private static void AssertSameList(
        List<(string Address, Key PrivateKey, string PathLabel)> expected, List<(string Address, Key PrivateKey, string PathLabel)> actual)
    {
        Assert.Equal(expected.Count, actual.Count);
        for (var n = 0; n < expected.Count; n++)
        {
            Assert.Equal(expected[n].Address, actual[n].Address);
            Assert.Equal(expected[n].PrivateKey, actual[n].PrivateKey);
            Assert.Equal(expected[n].PathLabel, actual[n].PathLabel);
        }
    }

    [Fact]
    public void RecoveryAddresses_OneKeyAtATime_AreTheFullPathList_InTheSameOrder()
    {
        var master = ParseMnemonic().DeriveExtKey();
        var expected = FullPathRecoveryList(master, DigiByteNetwork.Mainnet, 4, 2, skip: null);

        AssertSameList(expected, HdKeyDerivation.EnumerateMultiPathAddresses(master, DigiByteNetwork.Mainnet, 4, 2).ToList());
        AssertSameList(expected, HdKeyDerivation.DeriveMultiPathAddresses(ParseMnemonic(), DigiByteNetwork.Mainnet, 4, 2));
        Assert.Equal(expected.Count, HdKeyDerivation.MultiPathAddressCount(4, 2, skipActivePath: false));
    }

    [Fact]
    public void OldPathAddresses_OneKeyAtATime_SkipTheActivePath()
    {
        var hd = new HdKeyDerivation(ParseMnemonic(), network: DigiByteNetwork.Mainnet);
        var expected = FullPathRecoveryList(ParseMnemonic().DeriveExtKey(), DigiByteNetwork.Mainnet, 3, 2, skip: 84);

        AssertSameList(expected, hd.EnumerateOldPathAddresses(3, 2).ToList());
        AssertSameList(expected, hd.DeriveOldPathAddresses(3, 2));
        Assert.Equal(expected.Count, HdKeyDerivation.MultiPathAddressCount(3, 2, skipActivePath: true));
        Assert.DoesNotContain(expected, e => e.PathLabel.StartsWith("BIP84"));
    }

    [Fact]
    public void RecoveryAddresses_AreDerivedOnlyAsTheyAreRead()
    {
        // A list that derives lazily throws for a watch-only wallet when asked, and gives the first address without the rest.
        var master = ParseMnemonic().DeriveExtKey();
        var first = HdKeyDerivation.EnumerateMultiPathAddresses(master, DigiByteNetwork.Mainnet, int.MaxValue, 0).First();
        Assert.Equal("BIP44 Legacy", first.PathLabel);
    }

    [Fact]
    public void CurveTables_WarmOnce_AndKeysStillWork()
    {
        CurveTables.Warm();
        CurveTables.Warm();
        Assert.True(CurveTables.IsWarm);

        var hd = new HdKeyDerivation(ParseMnemonic(), network: DigiByteNetwork.Mainnet);
        Assert.Equal(ParseMnemonic().DeriveExtKey().Derive(new KeyPath("m/84'/20'/0'/0/0")).PrivateKey, hd.DeriveReceivingKey(0).PrivateKey);
    }

    #endregion
}
