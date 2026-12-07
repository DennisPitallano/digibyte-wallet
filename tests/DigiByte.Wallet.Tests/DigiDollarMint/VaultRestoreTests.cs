using DigiByte.Crypto.KeyGeneration;
using DigiByte.Wallet.Models;
using DigiByte.Wallet.Services.DigiDollarMint;

namespace DigiByte.Wallet.Tests.DigiDollarMint;

/// <summary>T043 (US3): finding vaults after a restore (spec 016 FR-017, research R7).</summary>
public class VaultRestoreTests
{
    private static NodeVault Vault(int n, string state = "open") =>
        new($"{n:x4}".PadLeft(64, '5'), 0, 1_000_000_000, 10_000, 0, 2000, 900, state, 100, null, null, null);

    [Fact]
    public async Task Testnet_AsksCoinType1_From0ToTheLastUsedPlus20_AndFindsAVaultAt35BehindAUsedIndexAt20()
    {
        var env = new MintTestEnv();
        await env.ChangeStateAsync(s => s with { Account = s.Account with { HighestUsedReceiveIndex = 20 } });
        env.Api.VaultsByKey[env.OwnerKeyHex(35)] = [Vault(35)];

        var list = await env.Service.RestoreVaultsAsync();

        var v = Assert.Single(list.Vaults);
        Assert.Equal(35, v.OwnerIndex);
        Assert.Equal(1, v.OwnerCoinType);
        var asked = env.Api.VaultCalls.Take(env.Api.VaultCalls.Count - 1).SelectMany(c => c).ToHashSet(StringComparer.OrdinalIgnoreCase);
        Assert.Contains(env.OwnerKeyHex(0), asked);
        Assert.Contains(env.OwnerKeyHex(40), asked);
        Assert.Contains(env.OwnerKeyHex(55), asked); // extended past the vault at 35
        Assert.DoesNotContain(env.OwnerKeyHex(56), asked); // nothing past the gap
        var saved = await env.SavedAsync();
        var owner = Assert.Single(saved.Addresses, a => a.Index == 35);
        Assert.Equal(DigiDollarAddressRole.Owner, owner.Role);
        Assert.Equal(36, saved.Account.NextReceiveIndex);
    }

    [Fact]
    public async Task AFreshWallet_AsksTheFirst20Keys_AndStops()
    {
        var env = new MintTestEnv();

        await env.Service.RestoreVaultsAsync();

        var asked = env.Api.OwnerKeysAsked.ToList();
        Assert.Equal(20, asked.Count);
        Assert.Contains(env.OwnerKeyHex(19), asked);
        Assert.DoesNotContain(env.OwnerKeyHex(20), asked);
    }

    [Fact]
    public async Task Mainnet_AlsoAsksCoreCoinType0_AndRecordsWhatItFinds()
    {
        var env = new MintTestEnv(network: "mainnet");
        env.Api.VaultsByKey[env.OwnerKeyHex(3)] = [Vault(3)];
        env.Api.VaultsByKey[env.OwnerKeyHex(7, DigiDollarKeyDerivation.CoreMainnetCoinType)] = [Vault(7)];

        var list = await env.Service.RestoreVaultsAsync();

        Assert.Equal(2, list.Vaults.Count);
        Assert.Contains(list.Vaults, v => v.OwnerCoinType == 20 && v.OwnerIndex == 3);
        Assert.Contains(list.Vaults, v => v.OwnerCoinType == 0 && v.OwnerIndex == 7);
        var saved = await env.SavedAsync();
        Assert.Contains(saved.Addresses, a => a.CoinType == 0 && a.Index == 7 && a.Role == DigiDollarAddressRole.Owner);
        Assert.Equal(4, saved.Account.NextReceiveIndex); // a Core-path find does not move the wallet's own counter
    }

    [Fact]
    public async Task ManyVaults_KeepExtending_InBatchesOfAtMost200()
    {
        var env = new MintTestEnv();
        for (var i = 0; i <= 230; i += 10) env.Api.VaultsByKey[env.OwnerKeyHex(i)] = [Vault(i)];

        var list = await env.Service.RestoreVaultsAsync();

        Assert.Equal(24, list.Vaults.Count);
        Assert.All(env.Api.VaultCalls, c => Assert.True(c.Count <= 200));
    }

    [Fact]
    public async Task Progress_ReportsKeysCheckedAndVaultsFound()
    {
        var env = new MintTestEnv();
        env.Api.VaultsByKey[env.OwnerKeyHex(2)] = [Vault(2)];
        var reports = new List<VaultRestoreProgress>();

        await env.Service.RestoreVaultsAsync(new SyncProgress<VaultRestoreProgress>(reports.Add));

        Assert.NotEmpty(reports);
        Assert.Equal(1, reports[^1].VaultsFound);
        Assert.True(reports[^1].KeysChecked >= 20);
    }

    [Fact]
    public async Task AFailedRead_ReturnsTheCachedListAsStale_AndRecordsNothing()
    {
        var env = new MintTestEnv();
        env.Api.ReadsDown = MintUnavailable.NodeSyncing;

        var list = await env.Service.RestoreVaultsAsync();

        Assert.True(list.Stale);
        Assert.Equal(MintUnavailable.NodeSyncing, list.StaleCause);
        Assert.Empty((await env.SavedAsync()).Addresses);
    }

    private sealed class SyncProgress<T>(Action<T> report) : IProgress<T>
    {
        public void Report(T value) => report(value);
    }
}
