using DigiByte.Crypto.KeyGeneration;
using DigiByte.Wallet.Models;
using DigiByte.Wallet.Services.DigiDollarMint;
using NBitcoin;

namespace DigiByte.Wallet.Tests.DigiDollarMint;

/// <summary>
/// Vaults minted in DigiByte Core, watched by the public keys of Core's <c>listdescriptors</c>: found by the same gap search
/// as a restore, listed apart and watch-only, never redeemed or counted here, and no private key is ever taken.
/// </summary>
public class CoreVaultWatchTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 8, 12, 0, 0, TimeSpan.Zero);

    /// <summary>A Core wallet: its own random seed, Taproot account at m/86'/0'/0'.</summary>
    private sealed class CoreWallet
    {
        public ExtKey Master { get; } = new();
        public ExtKey Account => Master.Derive(new KeyPath("86'/0'/0'"));
        public string Fingerprint => Convert.ToHexString(Master.Neuter().PubKey.GetHDFingerPrint().ToBytes()).ToLowerInvariant();
        public string Xpub => Account.Neuter().ToString(Network.Main);
        public string Xprv => Account.ToString(Network.Main);

        public string Descriptor(int branch, string hardened = "h") =>
            $"tr([{Fingerprint}/86{hardened}/0{hardened}/0{hardened}]{Xpub}/{branch}/*)#7k3q8m2d";

        /// <summary>Core's <c>listdescriptors</c> answer: its Taproot pair among the other kinds it keeps.</summary>
        public string ListDescriptors()
        {
            var segwit = Master.Derive(new KeyPath("84'/0'/0'")).Neuter().ToString(Network.Main);
            return $$"""
                {
                  "wallet_name": "core",
                  "descriptors": [
                    { "desc": "wpkh([{{Fingerprint}}/84h/0h/0h]{{segwit}}/0/*)#qwerty12", "timestamp": 1765000000, "active": true, "internal": false, "range": [0, 999], "next": 0 },
                    { "desc": "{{Descriptor(0)}}", "timestamp": 1765000000, "active": true, "internal": false, "range": [0, 999], "next": 3 },
                    { "desc": "{{Descriptor(1)}}", "timestamp": 1765000000, "active": true, "internal": true, "range": [0, 999], "next": 0 }
                  ]
                }
                """;
        }

        public string OwnerKeyHex(int branch, int index) =>
            Convert.ToHexString(Account.Derive((uint)branch).Derive((uint)index).PrivateKey.PubKey.TaprootInternalKey.ToBytes()).ToLowerInvariant();
    }

    private static NodeVault Vault(int n, string state = "open") =>
        new($"{n:x4}".PadLeft(64, 'c'), 0, 2_000_000_000, 25_000, 3, 2000, 900, state, 100, null, null, null);

    // ─── Reading the paste ───

    [Fact]
    public void ListDescriptorsOutput_GivesOneAccount_WithBothTaprootBranches()
    {
        var core = new CoreWallet();

        var read = CoreDescriptors.Read(core.ListDescriptors(), Now);

        Assert.Null(read.Problem);
        var w = Assert.Single(read.Watches);
        Assert.Equal(core.Xpub, w.ExtPubKey);
        Assert.Equal([0, 1], w.Branches);
        Assert.Equal(8, w.Id.Length);
    }

    [Fact]
    public void ApostropheHardenedSteps_AndASingleDescriptor_AreRead()
    {
        var core = new CoreWallet();

        var read = CoreDescriptors.Read(core.Descriptor(0, "'"), Now);

        Assert.Equal([0], Assert.Single(read.Watches).Branches);
    }

    [Fact]
    public void APrivateKey_RefusesTheWholePaste()
    {
        var core = new CoreWallet();
        var withSecret = core.ListDescriptors() + $"\n tr([{core.Fingerprint}/86h/0h/0h]{core.Xprv}/0/*)#abcdefgh";

        var read = CoreDescriptors.Read(withSecret, Now);

        Assert.Equal(CoreDescriptorProblem.PrivateKey, read.Problem);
        Assert.Empty(read.Watches);
    }

    [Fact]
    public void OnlyOtherKinds_IsNoTaproot_AndNoDescriptorAtAll_IsNoneFound()
    {
        var core = new CoreWallet();
        var segwitOnly = $"wpkh([{core.Fingerprint}/84h/0h/0h]{core.Xpub}/0/*)";

        Assert.Equal(CoreDescriptorProblem.NoTaproot, CoreDescriptors.Read(segwitOnly, Now).Problem);
        Assert.Equal(CoreDescriptorProblem.NoneFound, CoreDescriptors.Read("hello", Now).Problem);
        Assert.Equal(CoreDescriptorProblem.NoneFound, CoreDescriptors.Read("  ", Now).Problem);
    }

    [Fact]
    public void KeysForTheOtherNetwork_AreRefused_AndAMixKeepsOnlyThisNetworksKeys()
    {
        var core = new CoreWallet();
        var tpub = core.Account.Neuter().ToString(Network.TestNet);
        var testnetDescriptor = $"tr([{core.Fingerprint}/86h/1h/0h]{tpub}/0/*)";

        Assert.Equal(CoreDescriptorProblem.WrongNetwork, CoreDescriptors.Read(core.ListDescriptors(), Now, mainnet: false).Problem);
        Assert.Equal(CoreDescriptorProblem.WrongNetwork, CoreDescriptors.Read(testnetDescriptor, Now, mainnet: true).Problem);
        Assert.Equal(tpub, Assert.Single(CoreDescriptors.Read(testnetDescriptor, Now, mainnet: false).Watches).ExtPubKey);

        var mixed = CoreDescriptors.Read(core.ListDescriptors() + "\n" + testnetDescriptor, Now, mainnet: true);
        Assert.Equal(core.Xpub, Assert.Single(mixed.Watches).ExtPubKey);
        Assert.Equal(1, mixed.SkippedOtherNetwork); // the page says a key was left out, or the count looks short
        Assert.Equal(0, CoreDescriptors.Read(core.ListDescriptors(), Now, mainnet: true).SkippedOtherNetwork);
    }

    [Fact]
    public async Task AWrongNetworkPaste_SavesNothing()
    {
        var env = new MintTestEnv(); // testnet
        var core = new CoreWallet();

        var result = await env.Service.AddCoreWatchAsync(core.ListDescriptors());

        Assert.Equal(CoreDescriptorProblem.WrongNetwork, result.Problem);
        Assert.Empty(env.Api.VaultCalls);
        Assert.Empty((await env.SavedAsync()).CoreWatches);
    }

    [Fact]
    public void CoresAnswerFromALegacyWallet_IsExplained()
    {
        // As the Qt console shows it, and as digibyte-cli prints it.
        Assert.Equal(CoreDescriptorProblem.LegacyWallet,
            CoreDescriptors.Read("listdescriptors is not available for non-descriptor wallets (code -4)", Now).Problem);
        Assert.Equal(CoreDescriptorProblem.LegacyWallet,
            CoreDescriptors.Read("error code: -4\nerror message:\nlistdescriptors is not available for non-descriptor wallets", Now).Problem);
    }

    [Fact]
    public void Merge_AddsANewBranchToAKeyAlreadyWatched()
    {
        var core = new CoreWallet();
        var first = CoreDescriptors.Read(core.Descriptor(0), Now).Watches;
        var second = CoreDescriptors.Read(core.Descriptor(1), Now).Watches;

        var merged = CoreDescriptors.Merge(first, second);

        Assert.Equal([0, 1], Assert.Single(merged).Branches);
    }

    [Fact]
    public void OwnerKeys_FromTheXpub_AreTheKeysTheWalletDerivesOnCoresPath()
    {
        // The wallet's own Core-path (coin type 0) owner keys, read from the account's public key alone.
        var mnemonic = new Mnemonic(Wordlist.English, WordCount.Twelve);
        var hd = new DigiDollarKeyDerivation(mnemonic, "", "mainnet", DigiDollarKeyDerivation.CoreMainnetCoinType);
        var account = mnemonic.DeriveExtKey().Derive(new KeyPath("86'/0'/0'")).Neuter();

        for (var i = 0; i < 3; i++)
            Assert.Equal(Convert.ToHexString(hd.Derive(DigiDollarChain.Receive, i).InternalKey.ToBytes()).ToLowerInvariant(),
                CoreDescriptors.OwnerKeyHex(account, 0, i));
    }

    // ─── Watching ───

    [Fact]
    public async Task Adding_FindsCoreVaults_PastTheGap_AndListsThemApartAsWatchOnly()
    {
        var env = new MintTestEnv(network: "mainnet");
        var core = new CoreWallet();
        env.Api.VaultsByKey[core.OwnerKeyHex(0, 2)] = [Vault(2)];
        env.Api.VaultsByKey[core.OwnerKeyHex(0, 21)] = [Vault(21, "unlockable")]; // only reached because the find at 2 extends the gap
        env.Api.VaultsByKey[core.OwnerKeyHex(1, 4)] = [Vault(4, "redeemed")];

        var result = await env.Service.AddCoreWatchAsync(core.ListDescriptors());

        Assert.Null(result.Problem);
        Assert.Null(result.Unavailable);
        Assert.Empty(result.List.Vaults);
        Assert.Equal(3, result.List.CoreVaults.Count);
        Assert.All(result.List.CoreVaults, v => Assert.True(v.WatchOnly));
        Assert.Contains(result.List.CoreVaults, v => v.CoreBranch == 0 && v.OwnerIndex == 21 && v.State == VaultState.Unlockable);
        Assert.Contains(result.List.CoreVaults, v => v.CoreBranch == 1 && v.OwnerIndex == 4 && v.State == VaultState.Redeemed);
        Assert.DoesNotContain(core.OwnerKeyHex(0, 42), env.Api.OwnerKeysAsked);
        Assert.Equal(default, env.Service.GetTotals()); // Core's DGB is not this wallet's

        var saved = await env.SavedAsync();
        Assert.Equal(core.Xpub, Assert.Single(saved.CoreWatches).ExtPubKey);
        Assert.DoesNotContain(saved.Addresses, a => a.Role == DigiDollarAddressRole.Owner); // nothing joins the wallet's own keys
    }

    [Fact]
    public async Task AVaultTheWalletOwns_IsListedOnce_AsItsOwn_EvenWhenACoreKeyFindsItToo()
    {
        // A Core wallet built on this wallet's seed: its tr() account is the wallet's own coin-type-0 path on mainnet.
        var env = new MintTestEnv(network: "mainnet");
        var core = new CoreWallet();
        var shared = Vault(7);
        env.Api.VaultsByKey[env.OwnerKeyHex(7, DigiDollarKeyDerivation.CoreMainnetCoinType)] = [shared];
        env.Api.VaultsByKey[core.OwnerKeyHex(0, 7)] = [shared];
        await env.Service.RestoreVaultsAsync();

        var list = (await env.Service.AddCoreWatchAsync(core.Descriptor(0))).List;

        Assert.Single(list.Vaults, v => v.MintTxid == shared.MintTxid);
        Assert.DoesNotContain(list.CoreVaults, v => v.MintTxid == shared.MintTxid);
    }

    [Fact]
    public async Task ACoreVault_IsNeverRedeemedHere()
    {
        var env = new MintTestEnv(network: "mainnet");
        var core = new CoreWallet();
        env.Api.VaultsByKey[core.OwnerKeyHex(0, 0)] = [Vault(0, "unlockable")];
        var vault = Assert.Single((await env.Service.AddCoreWatchAsync(core.ListDescriptors())).List.CoreVaults);

        var prep = await env.Service.PrepareRedeemAsync(vault.Key);

        Assert.IsNotType<RedeemPrepResult.Prepared>(prep);
    }

    [Fact]
    public async Task APrivateKeyPaste_SavesNothing_AndAsksTheNodeNothing()
    {
        var env = new MintTestEnv(network: "mainnet");
        var core = new CoreWallet();

        var result = await env.Service.AddCoreWatchAsync($"tr({core.Xprv}/0/*)");

        Assert.Equal(CoreDescriptorProblem.PrivateKey, result.Problem);
        Assert.Empty(env.Api.VaultCalls);
        Assert.Empty((await env.SavedAsync()).CoreWatches);
    }

    [Fact]
    public async Task Refresh_ReadsCoreVaultsAgain_AndANodeOutageKeepsTheLastList()
    {
        var env = new MintTestEnv(network: "mainnet");
        var core = new CoreWallet();
        env.Api.VaultsByKey[core.OwnerKeyHex(0, 1)] = [Vault(1)];
        await env.Service.AddCoreWatchAsync(core.Descriptor(0));

        env.Api.VaultsByKey[core.OwnerKeyHex(0, 1)] = [Vault(1, "unlockable")];
        var fresh = await env.Service.RefreshVaultsAsync();
        Assert.Equal(VaultState.Unlockable, Assert.Single(fresh.CoreVaults).State);

        env.Api.Down = true;
        var stale = await env.Service.RefreshVaultsAsync();
        Assert.True(stale.CoreStale);
        Assert.Equal(VaultState.Unlockable, Assert.Single(stale.CoreVaults).State);
        // The note says why, and each row when the node last confirmed it (FR-018).
        Assert.Equal(MintUnavailableKind.Unreachable, stale.CoreStaleCause?.Kind);
        Assert.NotNull(fresh.CoreLastConfirmedAt);
        Assert.Equal(fresh.CoreLastConfirmedAt, stale.CoreLastConfirmedAt);
        Assert.Null(fresh.CoreStaleCause);
    }

    [Fact]
    public async Task Removing_StopsWatching_AndItsVaultsLeave()
    {
        var env = new MintTestEnv(network: "mainnet");
        var core = new CoreWallet();
        env.Api.VaultsByKey[core.OwnerKeyHex(0, 0)] = [Vault(0)];
        var added = await env.Service.AddCoreWatchAsync(core.ListDescriptors());

        var list = await env.Service.RemoveCoreWatchAsync(Assert.Single(added.Added).Id);

        Assert.Empty(list.CoreVaults);
        Assert.Empty(await env.Service.GetCoreWatchesAsync());
        var calls = env.Api.VaultCalls.Count;
        await env.Service.RefreshVaultsAsync();
        Assert.DoesNotContain(core.OwnerKeyHex(0, 0), env.Api.VaultCalls.Skip(calls).SelectMany(c => c));
    }
}
