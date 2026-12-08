using DigiByte.Crypto.KeyGeneration;
using DigiByte.Wallet.Services;
using DigiByte.Wallet.Storage;
using DigiByte.Web.Services;
using NBitcoin;
using static DigiByte.Wallet.Tests.ChangeAddressTests;

namespace DigiByte.Wallet.Tests;

/// <summary>
/// The work an unlock starts, which runs on the page's only thread in the browser: the seed comes from the crypto service
/// (the browser does it natively), the address search does no needless lookups and reports its progress, and a home page
/// left while it was loading leaves no background check behind.
/// </summary>
public class UnlockWorkTests
{
    /// <summary>Stores the seed as is, and counts the BIP39 seeds it is asked for.</summary>
    private sealed class SeedCountingCrypto : LegacyCryptoBase, ICryptoService
    {
        public int Seeds;

        public override Task<byte[]> EncryptAsync(byte[] plaintext, string pin) => Task.FromResult(plaintext);
        public override Task<byte[]?> DecryptAsync(byte[] ciphertext, string pin) => Task.FromResult<byte[]?>(ciphertext);

        Task<byte[]> ICryptoService.Bip39SeedAsync(string sentence, string passphrase)
        {
            Interlocked.Increment(ref Seeds);
            return Task.FromResult(Bip39.Seed(sentence, passphrase));
        }
    }

    // ─── The BIP39 seed ───

    [Theory]
    [InlineData("abandon abandon abandon abandon abandon abandon abandon abandon abandon abandon abandon about", "TREZOR",
        "c55257c360c07c72029aebc1b53c05ed0362ada38ead3e3e9efa3708e53495531f09a6987599d18264c1e1c92f2cf141630c7a3c4ab7c81b2f001698e7463b04")]
    [InlineData("zoo zoo zoo zoo zoo zoo zoo zoo zoo zoo zoo wrong", "TREZOR",
        "ac27495480225222079d7be181583751e86f571027b0497b5b5d11218e0a8a13332572917f0f8e5a589620c6f15b11c61dee327651a14c34e18231052e48c069")]
    public void Bip39Seed_MatchesThePublishedVectors(string sentence, string passphrase, string hex) =>
        Assert.Equal(hex, Convert.ToHexString(Bip39.Seed(sentence, passphrase)).ToLowerInvariant());

    [Theory]
    [InlineData("legal winner thank year wave sausage worth useful legal winner thank yellow")]
    [InlineData("  legal winner thank year wave sausage worth useful legal winner thank yellow  ")]
    [InlineData("LEGAL Winner thank year wave sausage worth useful legal winner thank yellow")]
    public void Bip39Seed_OfTheParsedPhrase_IsWhatNBitcoinDerives(string words)
    {
        Mnemonic mnemonic;
        try { mnemonic = MnemonicGenerator.FromWords(words); }
        catch (Exception) { return; } // a form the wallet refuses never reaches the seed

        Assert.Equal(mnemonic.DeriveSeed(), Bip39.Seed(mnemonic.ToString(), ""));
    }

    [Fact]
    public async Task CreateAndUnlock_TakeTheSeedFromTheCryptoService_AndGiveTheSameAddresses()
    {
        var env = new Env();
        var crypto = new SeedCountingCrypto();
        WalletService NewService()
        {
            var service = new WalletService(new WalletKeyStore(env.Storage), crypto, env.Chain, new TransactionTracker(env.Storage));
            service.SetNetworkMode("mainnet");
            return service;
        }

        var created = NewService();
        await created.CreateWalletAsync("Test", env.Words, Pin);
        Assert.Equal(1, crypto.Seeds);
        Assert.Equal(env.ReceiveAddress(0), await created.GetReceivingAddressAsync());

        var reopened = NewService();
        Assert.True(await reopened.UnlockWalletAsync(created.ActiveWallet!.Id, Pin));
        Assert.Equal(2, crypto.Seeds);
        Assert.Equal(env.ReceiveAddress(0), await reopened.GetReceivingAddressAsync());
        Assert.Contains(env.ChangeAddress(3), reopened.GetAllAddresses());
    }

    // ─── The address search ───

    [Fact]
    public async Task DevelopmentFallback_WithNoExplorerAnswering_CallsTheAddressUnused()
    {
        var explorer = new ScriptedExplorer("e") { Fails = true };
        var dev = new FallbackBlockchainService(new FakeNodeApi().Client(), [explorer], new HttpClient(), isDevelopment: true,
            mock: new MockBlockchainService());

        // The demo data called every address used, so the search walked its whole limit on both chains at every unlock.
        Assert.False(await dev.HasAddressHistoryAsync("DPSNEw5UmtUMQwTZPNoiUFDmCLu3Tp5SrK"));
    }

    [Fact]
    public async Task ProductionFallback_WithNoExplorerAnswering_StillThrows()
    {
        var explorer = new ScriptedExplorer("e") { Fails = true };
        var prod = new FallbackBlockchainService(new FakeNodeApi().Client(), [explorer], new HttpClient(), isDevelopment: false,
            mock: new MockBlockchainService());

        await Assert.ThrowsAnyAsync<Exception>(() => prod.HasAddressHistoryAsync("DPSNEw5UmtUMQwTZPNoiUFDmCLu3Tp5SrK"));
    }

    [Fact]
    public async Task Regtest_HasNoAddressSearch_AndCountsAsSettled()
    {
        var env = new Env();
        var service = env.NewService();
        await service.CreateWalletAsync("Test", env.Words, Pin);
        service.SetNetworkMode("regtest");
        // A fresh unlock, so no search started on mainnet carries over.
        var reopened = env.NewService();
        reopened.SetNetworkMode("regtest");
        Assert.True(await reopened.UnlockWalletAsync(service.ActiveWallet!.Id, Pin));
        var before = env.Chain.HistoryLookups;

        await reopened.GetBalanceAsync();

        Assert.Equal(before, env.Chain.HistoryLookups);
        Assert.True(reopened.AddressesSettled);
        Assert.Equal(0, reopened.AddressesChecked);
    }

    [Fact]
    public async Task Search_CountsEveryLookup_AndReportsProgressAsItGoes()
    {
        var env = new Env();
        var service = await env.CreateFundedAsync();
        var walletId = service.ActiveWallet!.Id;
        var reports = new List<(string Wallet, int Checked)>();
        service.AddressSearchProgressed += id => { lock (reports) reports.Add((id, service.AddressesChecked)); };
        var before = env.Chain.HistoryLookups;

        await service.GetBalanceAsync();
        Assert.True(service.AddressesSettled);

        var lookups = env.Chain.HistoryLookups - before;
        Assert.True(lookups > 0);
        Assert.Equal(lookups, service.AddressesChecked);
        Assert.Equal(lookups / WalletService.AddressSearchProgressStep, reports.Count);
        Assert.All(reports, r => Assert.Equal(walletId, r.Wallet));
        Assert.All(reports, r => Assert.True(r.Checked >= WalletService.AddressSearchProgressStep));
    }

    // ─── The home page's background check ───

    [Fact]
    public async Task RefreshLoop_StoppedBeforeItStarted_NeverStarts()
    {
        // Home is left while still loading: it is disposed (stopping the loop) before its loading reaches Start.
        var loop = new AutoRefreshLoop(null!);
        await loop.StopAsync();

        loop.Start(() => Task.CompletedTask);

        Assert.False(loop.IsRunning);
    }

    [Fact]
    public async Task RefreshLoop_Started_RunsUntilStopped()
    {
        var loop = new AutoRefreshLoop(null!);
        loop.Start(() => Task.CompletedTask);
        Assert.True(loop.IsRunning);

        await loop.StopAsync();
        Assert.False(loop.IsRunning);
    }
    // ─── Recovery scans ───

    private sealed class Percent : IProgress<int>
    {
        public readonly List<int> Values = [];
        public void Report(int value) { lock (Values) Values.Add(value); }
    }

    [Fact]
    public async Task ExternalPhraseScan_TakesTheSeedFromTheCryptoService_AndFindsFundsOnOldPaths()
    {
        var env = new Env();
        var crypto = new SeedCountingCrypto();
        var service = new WalletService(new WalletKeyStore(env.Storage), crypto, env.Chain, new TransactionTracker(env.Storage));
        service.SetNetworkMode("mainnet");

        var phrase = string.Join(' ', new Mnemonic(Wordlist.English, WordCount.Twelve).Words);
        var key = MnemonicGenerator.FromWords(phrase).DeriveExtKey().Derive(new KeyPath("m/49'/20'/0'/1/4")).PrivateKey;
        var funded = key.PubKey.GetAddress(ScriptPubKeyType.SegwitP2SH, ChangeAddressTests.Network).ToString();
        env.Chain.Credit(funded, 5 * OneDgb);
        var progress = new Percent();

        var found = await service.ScanExternalMnemonicAsync(phrase, progress);

        Assert.Equal(1, crypto.Seeds);
        var hit = Assert.Single(found);
        Assert.Equal(funded, hit.Address);
        Assert.Equal("BIP49 SegWit-P2SH", hit.PathLabel);
        Assert.Equal(key, hit.PrivateKey);
        Assert.Equal(100, progress.Values[^1]);
        Assert.Equal(HdKeyDerivation.MultiPathAddressCount(20, 5, skipActivePath: false), progress.Values.Count);
    }

    [Fact]
    public async Task OldPathScan_LooksAtEveryOldAddress_AndEndsAtFullProgress()
    {
        var env = new Env();
        var service = env.NewService();
        await service.CreateWalletAsync("Test", env.Words, Pin);
        var key = MnemonicGenerator.FromWords(env.Words).DeriveExtKey().Derive(new KeyPath("m/44'/20'/0'/0/19")).PrivateKey;
        var funded = key.PubKey.GetAddress(ScriptPubKeyType.Legacy, ChangeAddressTests.Network).ToString();
        env.Chain.Credit(funded, 2 * OneDgb);
        var progress = new Percent();

        var found = await service.ScanCurrentWalletOldPathsAsync(progress);

        Assert.Equal(funded, Assert.Single(found).Address);
        Assert.Equal(HdKeyDerivation.MultiPathAddressCount(20, 10, skipActivePath: true), progress.Values.Count);
        Assert.Equal(100, progress.Values[^1]);
        Assert.Equal(progress.Values.OrderBy(v => v), progress.Values);
    }
}
