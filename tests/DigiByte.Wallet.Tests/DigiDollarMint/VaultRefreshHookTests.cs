using DigiByte.Wallet.Models;
using DigiByte.Wallet.Services;
using DigiByte.Wallet.Services.DigiDollarMint;
using DigiByte.Wallet.Storage;

namespace DigiByte.Wallet.Tests.DigiDollarMint;

/// <summary>T046 (US3): the DigiDollar refresh also refreshes the vaults, and a vault failure never touches DigiDollar (FR-016, FR-031).</summary>
public class VaultRefreshHookTests
{
    private sealed class RecordingRefresher : IDdVaultRefresher
    {
        public int Refreshes { get; private set; }
        public int Restores { get; private set; }
        public bool Throw { get; set; }

        public Task<VaultList> RefreshVaultsAsync(CancellationToken ct = default)
        {
            Refreshes++;
            return Throw ? throw new InvalidOperationException("vaults broke") : Task.FromResult(VaultList.Empty);
        }

        public Task<VaultList> RestoreVaultsAsync(IProgress<VaultRestoreProgress>? progress = null, CancellationToken ct = default)
        {
            Restores++;
            return Throw ? throw new InvalidOperationException("vaults broke") : Task.FromResult(VaultList.Empty);
        }
    }

    private static (DigiDollarService Service, RecordingRefresher Vaults, FakeDdNodeApi Api) Make()
    {
        var vaults = new RecordingRefresher();
        var api = new FakeDdNodeApi();
        var service = new DigiDollarService(FakeSessionProvider.Fresh(), api, new DigiDollarStore(new TestMemoryStorage(), new TestAesCrypto()),
            new FakeDdFeeSource(), () => MintTestEnv.Start, vaults);
        return (service, vaults, api);
    }

    [Fact]
    public async Task TheFirstRefresh_RunsTheRestoreScan_AndThenTheVaultRestore()
    {
        var (service, vaults, _) = Make();

        await service.RefreshAsync();

        Assert.Equal(1, vaults.Restores);
        Assert.Equal(0, vaults.Refreshes);
    }

    [Fact]
    public async Task ALaterRefresh_RefreshesTheVaults()
    {
        var (service, vaults, _) = Make();
        await service.RefreshAsync();

        await service.RefreshAsync();

        Assert.Equal(1, vaults.Refreshes);
    }

    [Fact]
    public async Task ARefreshAfterTheRescanInterval_RestoresTheVaults_SoAVaultMintedOnAnotherDeviceShows()
    {
        var vaults = new RecordingRefresher();
        var clock = MintTestEnv.Start;
        var service = new DigiDollarService(FakeSessionProvider.Fresh(), new FakeDdNodeApi(),
            new DigiDollarStore(new TestMemoryStorage(), new TestAesCrypto()), new FakeDdFeeSource(), () => clock, vaults);
        await service.RefreshAsync();

        clock += DigiDollarService.RescanInterval;
        await service.RefreshAsync();

        Assert.Equal(2, vaults.Restores);
        Assert.Equal(0, vaults.Refreshes);
    }

    [Fact]
    public async Task AnExplicitRestoreScan_AlsoRestoresTheVaults()
    {
        var (service, vaults, _) = Make();

        await service.ScanAsync();

        Assert.Equal(1, vaults.Restores);
    }

    [Fact]
    public async Task AVaultFailure_LeavesTheDigiDollarResultUnchanged()
    {
        var (service, vaults, _) = Make();
        var expected = await service.RefreshAsync();
        vaults.Throw = true;

        var dashboard = await service.RefreshAsync();

        Assert.Equal(expected.State, dashboard.State);
        Assert.Equal(expected.Balance?.ConfirmedCents, dashboard.Balance?.ConfirmedCents);
        Assert.Equal(expected.Balance?.PendingCents, dashboard.Balance?.PendingCents);
        Assert.Equal(expected.History.Count, dashboard.History.Count);
    }

    [Fact]
    public async Task TheRealMintService_RefreshesThroughTheHook_UnderTheSharedGate()
    {
        var env = new MintTestEnv();
        env.Fees.Add(1, MintTestEnv.Whale);
        var minted = Assert.IsType<MintResult.Minted>(await env.Service.MintAsync(await env.QuoteAsync())).Attempt;
        var service = new DigiDollarService(env.Sessions, env.Api, env.Store, env.Fees, () => env.Clock, env.Service);

        await service.RefreshAsync(); // first open on this store: the restore path
        await service.RefreshAsync();

        Assert.Contains(minted.OwnerKeyHex, env.Api.OwnerKeysAsked);
        Assert.Single((await env.SavedAsync()).MintAttempts); // neither service overwrote the other
    }
}
