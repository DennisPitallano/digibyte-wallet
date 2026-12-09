using DigiByte.Wallet.Models;
using DigiByte.Wallet.Services.DigiDollarMint;
using DigiByte.Web.Services;
using Xunit;

namespace DigiByte.Wallet.Tests.DigiDollarMint;

/// <summary>
/// Spec 016 FR-047: an unlock reminder reaches Home without opening the hub. Due reminders come from the saved vault list, so the
/// reminders reload whenever that list changes and refresh it in the background (at most every five minutes) while a vault is locked.
/// </summary>
public class DdRemindersTests
{
    private DateTimeOffset _now = new(2026, 12, 8, 9, 0, 0, TimeSpan.Zero);

    private static Vault V(char id, VaultState state) => new()
    {
        MintTxid = new string(id, 64),
        CollateralVout = 0,
        State = state,
        CollateralSats = 1,
        PrincipalCents = 10_000,
        Tier = 0,
        UnlockHeight = 1000,
        OwnerKeyHex = "",
        OwnerIndex = 0,
        OwnerCoinType = 1,
    };

    [Fact]
    public async Task AVaultThatTurnsReadyOnTheBackgroundRefreshShowsUp()
    {
        var mint = new FakeMint { Saved = [V('a', VaultState.Open)] };
        mint.OnRefresh = () => mint.Due = [V('a', VaultState.Unlockable)];
        var reminders = new DdReminders(mint, () => _now);
        var changed = 0;
        reminders.Changed += () => changed++;

        await reminders.LoadAsync();

        Assert.Equal(1, mint.Refreshes);
        Assert.Single(reminders.Due);
        Assert.Equal(1, changed);
    }

    /// <summary>Several ready at once share one card on Home; opening or dismissing it clears them all.</summary>
    [Fact]
    public async Task DismissAllClearsEveryCardOnce()
    {
        var mint = new FakeMint { Saved = [V('a', VaultState.Unlockable), V('b', VaultState.Unlockable)] };
        mint.Due = [V('a', VaultState.Unlockable), V('b', VaultState.Unlockable)];
        var reminders = new DdReminders(mint, () => _now);
        await reminders.LoadAsync();
        Assert.Equal(2, reminders.Due.Count);
        var changed = 0;
        reminders.Changed += () => changed++;

        reminders.DismissAll();
        reminders.DismissAll();

        Assert.Empty(reminders.Due);
        Assert.Equal(1, changed);
    }

    [Fact]
    public async Task WithNothingLockedThereIsNoBackgroundRefresh()
    {
        var mint = new FakeMint { Saved = [V('a', VaultState.Redeemed), V('b', VaultState.Unlockable)] };
        await new DdReminders(mint, () => _now).LoadAsync();
        Assert.Equal(0, mint.Refreshes);
    }

    [Fact]
    public async Task AConfirmingVaultAlsoCountsAsLocked()
    {
        var mint = new FakeMint { Saved = [V('a', VaultState.Pending)] };
        await new DdReminders(mint, () => _now).LoadAsync();
        Assert.Equal(1, mint.Refreshes);
    }

    [Fact]
    public async Task TheBackgroundRefreshRunsAtMostEveryFiveMinutes()
    {
        var mint = new FakeMint { Saved = [V('a', VaultState.Open)] };
        var reminders = new DdReminders(mint, () => _now);

        await reminders.LoadAsync();
        _now = _now.AddMinutes(4);
        await reminders.LoadAsync();
        Assert.Equal(1, mint.Refreshes);

        _now = _now.AddMinutes(2);
        await reminders.LoadAsync();
        Assert.Equal(2, mint.Refreshes);
    }

    [Fact]
    public async Task AVaultListChangeElsewhereBringsDueRemindersIn()
    {
        var mint = new FakeMint();
        var reminders = new DdReminders(mint, () => _now);

        mint.Due = [V('a', VaultState.Unlockable)];
        mint.RaiseChanged(); // e.g. the hub refreshed the list
        await mint.LastTake;

        Assert.Single(reminders.Due);
    }

    [Fact]
    public async Task AReminderShowsOnceAndDismissRemovesIt()
    {
        var mint = new FakeMint { Due = [V('a', VaultState.Unlockable)] };
        var reminders = new DdReminders(mint, () => _now);
        await reminders.LoadAsync();
        mint.RaiseChanged();
        await mint.LastTake;
        Assert.Single(reminders.Due);

        reminders.Dismiss(new VaultKey(new string('a', 64), 0));
        Assert.Empty(reminders.Due);
    }

    [Fact]
    public async Task AFailedReadLeavesTheRemindersAsTheyWere()
    {
        var mint = new FakeMint { Saved = [V('a', VaultState.Open)], FailRefresh = true };
        var reminders = new DdReminders(mint, () => _now);
        await reminders.LoadAsync(); // no throw
        Assert.Empty(reminders.Due);
    }

    [Fact]
    public void DisposeStopsListening()
    {
        var mint = new FakeMint();
        new DdReminders(mint, () => _now).Dispose();
        Assert.False(mint.HasListeners);
    }

    /// <summary>The mint service as the reminders see it: a saved list, a refresh, and due reminders handed out once.</summary>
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
