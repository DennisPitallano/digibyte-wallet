using DigiByte.Wallet.Models;
using DigiByte.Wallet.Services.DigiDollarMint;
using DigiByte.Web.Services;
using Xunit;

namespace DigiByte.Wallet.Tests.DigiDollarMint;

/// <summary>The development-only sample vaults: on only in Development with the setting, never saved, never redeemed.</summary>
public class DevSampleVaultsTests
{
    [Theory]
    [InlineData(true, "true", true)]
    [InlineData(true, "True", true)]
    [InlineData(true, "false", false)]
    [InlineData(true, null, false)]
    [InlineData(false, "true", false)]   // a published build is never Development
    public void Used_only_in_development_with_the_setting_on(bool isDevelopment, string? setting, bool expected)
    {
        Assert.Equal(expected, DevSampleVaults.ShouldUse(isDevelopment, setting));
    }

    [Fact]
    public void The_production_settings_never_name_it()
    {
        var path = Path.Combine(RepoRoot(), "src", "DigiByte.Web", "wwwroot", "appsettings.json");
        Assert.DoesNotContain("DevSampleVaults", File.ReadAllText(path));
    }

    [Fact]
    public void The_development_settings_leave_it_off()
    {
        var path = Path.Combine(RepoRoot(), "src", "DigiByte.Web", "wwwroot", "appsettings.Development.json");
        Assert.Contains("\"DevSampleVaults\": false", File.ReadAllText(path));
    }

    [Fact]
    public async Task Adds_one_vault_of_each_kind_ahead_of_the_real_ones()
    {
        var real = Vault("aa", VaultState.Open);
        var mint = new DevSampleVaults(new FakeMint { Saved = [real] });

        var list = await mint.GetVaultsAsync();

        Assert.Equal(5, list.Vaults.Count);
        Assert.Same(real, list.Vaults[^1]);
        Assert.Equal([VaultState.Unlockable, VaultState.Open, VaultState.RedeemPending, VaultState.Redeemed],
            list.Vaults.Take(4).Select(v => v.State));
        Assert.All(list.Vaults.Take(4), v => Assert.True(DevSampleVaults.IsSample(v.Key)));
        Assert.False(DevSampleVaults.IsSample(real.Key));
    }

    [Fact]
    public async Task A_refresh_also_carries_the_samples()
    {
        var list = await new DevSampleVaults(new FakeMint()).RefreshVaultsAsync();
        Assert.Single(list.Vaults, v => v.State == VaultState.Unlockable);
    }

    [Fact]
    public async Task A_sample_is_refused_before_anything_is_built()
    {
        var inner = new FakeMint();
        var mint = new DevSampleVaults(inner);
        var ready = (await mint.GetVaultsAsync()).Vaults[0];

        var result = await mint.PrepareRedeemAsync(ready.Key);

        var refused = Assert.IsType<RedeemPrepResult.Refused>(result);
        Assert.Equal("dev-sample-vault", refused.Refusal.Code);
    }

    [Fact]
    public void Totals_count_the_open_and_ready_samples()
    {
        var totals = new DevSampleVaults(new FakeMint()).GetTotals();
        Assert.Equal(10_000 + 50_000, totals.DdMintedCents);
    }

    [Fact]
    public void Ready_and_open_samples_sit_either_side_of_the_tip()
    {
        var samples = DevSampleVaults.Samples(1_000_000);
        Assert.True(samples[0].UnlockHeight < 1_000_000);
        Assert.Equal(0, samples[0].BlocksToUnlock);
        Assert.True(samples[1].UnlockHeight > 1_000_000);
        Assert.Equal(samples[1].UnlockHeight - 1_000_000, samples[1].BlocksToUnlock);
    }

    private static Vault Vault(string id, VaultState state) => new()
    {
        MintTxid = id, CollateralVout = 0, State = state, CollateralSats = 1, PrincipalCents = 1, Tier = 0, UnlockHeight = 1,
        OwnerKeyHex = "00", OwnerIndex = 0, OwnerCoinType = 20,
    };

    private static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "src", "DigiByte.Web"))) dir = dir.Parent;
        return dir?.FullName ?? throw new DirectoryNotFoundException("repo root");
    }

    private sealed class FakeMint : IDigiDollarMintService
    {
        public IReadOnlyList<Vault> Saved { get; set; } = [];
        public IReadOnlyList<Vault> Due { get; set; } = [];
        public Action? OnRefresh { get; set; }
        public bool FailRefresh { get; set; }
        public int Refreshes { get; private set; }
        public Task LastTake { get; private set; } = Task.CompletedTask;
        public bool HasListeners => Changed is not null;

        public event Action? Changed;

        public void RaiseChanged() => Changed?.Invoke();

        public Task<VaultList> GetVaultsAsync(CancellationToken ct = default) =>
            Task.FromResult(new VaultList(Saved, false, null, null, 0));

        public Task<VaultList> RefreshVaultsAsync(CancellationToken ct = default)
        {
            Refreshes++;
            if (FailRefresh) throw new HttpRequestException("node down");
            OnRefresh?.Invoke();
            Changed?.Invoke();
            return GetVaultsAsync(ct);
        }

        public Task<IReadOnlyList<Vault>> TakeDueRemindersAsync(CancellationToken ct = default)
        {
            var due = Due;
            Due = [];
            var result = Task.FromResult(due);
            LastTake = result;
            return result;
        }

        public Task<VaultList> RestoreVaultsAsync(IProgress<VaultRestoreProgress>? progress = null, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<QuoteResult> GetQuoteAsync(long amountCents, int tier, CancellationToken ct = default, IProgress<QuotePhase>? progress = null) => throw new NotSupportedException();
        public Task<MintResult> MintAsync(MintQuote quote, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<RedeemPrepResult> PrepareRedeemAsync(VaultKey vault, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<RedeemResult> RedeemAsync(PreparedRedeem redeem, CancellationToken ct = default) => throw new NotSupportedException();
        public MintTotals GetTotals() => default;
        public Task<MintAttempt?> GetLatestMintAttemptAsync(CancellationToken ct = default) => Task.FromResult<MintAttempt?>(null);
        public Task<long> GetPendingRedeemBurnCentsAsync(CancellationToken ct = default) => Task.FromResult(0L);
        public Task<bool> GetLabsMintEnabledAsync(CancellationToken ct = default) => Task.FromResult(false);
        public Task SetLabsMintEnabledAsync(bool enabled, CancellationToken ct = default) => Task.CompletedTask;
        public Task SetReminderAsync(VaultKey vault, bool enabled, CancellationToken ct = default) => Task.CompletedTask;
        public Task<CoreWatchResult> AddCoreWatchAsync(string coreOutput, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<VaultList> RemoveCoreWatchAsync(string id, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<CoreWatch>> GetCoreWatchesAsync(CancellationToken ct = default) => Task.FromResult<IReadOnlyList<CoreWatch>>([]);
    }
}
