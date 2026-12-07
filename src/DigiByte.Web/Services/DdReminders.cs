using DigiByte.Wallet.Models;
using DigiByte.Wallet.Services.DigiDollarMint;

namespace DigiByte.Web.Services;

/// <summary>
/// Unlock-day reminders due this session (spec 016 FR-047, research R11). The mint service hands each due reminder out once;
/// this keeps it on screen, on the hub and on Home, until the user dismisses it or opens the vault. Due reminders come from the
/// saved vault list, so this reloads them whenever that list changes, and while a vault is still locked it refreshes the list
/// in the background at most every five minutes so a vault that turned unlockable shows up without opening the hub first.
/// </summary>
public sealed class DdReminders : IDisposable
{
    private static readonly TimeSpan RefreshEvery = TimeSpan.FromMinutes(5);

    private readonly IDigiDollarMintService _mint;
    private readonly Func<DateTimeOffset> _now;
    private readonly List<Vault> _due = [];
    private DateTimeOffset _lastRefresh = DateTimeOffset.MinValue;

    public DdReminders(IDigiDollarMintService mint) : this(mint, () => DateTimeOffset.UtcNow) { }

    public DdReminders(IDigiDollarMintService mint, Func<DateTimeOffset> now)
    {
        _mint = mint;
        _now = now;
        _mint.Changed += OnMintChanged;
    }

    public event Action? Changed;

    public IReadOnlyList<Vault> Due => _due;

    /// <summary>Show what is due now, then refresh the vault list in the background if a locked vault may have opened.</summary>
    public async Task LoadAsync(CancellationToken ct = default)
    {
        await TakeAsync(ct);
        if (_now() - _lastRefresh < RefreshEvery) return;
        VaultList saved;
        try { saved = await _mint.GetVaultsAsync(ct); }
        catch (OperationCanceledException) { throw; }
        catch { return; }
        if (!saved.Vaults.Any(v => v.State is VaultState.Open or VaultState.Pending)) return;
        _lastRefresh = _now();
        try { await _mint.RefreshVaultsAsync(ct); } // raises Changed, which takes what turned due
        catch (OperationCanceledException) { throw; }
        catch { /* the saved list stands */ }
    }

    public void Dismiss(VaultKey key)
    {
        if (_due.RemoveAll(v => v.Key == key) > 0) Changed?.Invoke();
    }

    /// <summary>Clear every card: the one "N vaults ready" card was opened or dismissed.</summary>
    public void DismissAll()
    {
        if (_due.Count == 0) return;
        _due.Clear();
        Changed?.Invoke();
    }

    private async Task TakeAsync(CancellationToken ct)
    {
        IReadOnlyList<Vault> taken;
        try { taken = await _mint.TakeDueRemindersAsync(ct); }
        catch (OperationCanceledException) { throw; }
        catch { return; }
        var added = false;
        foreach (var v in taken.Where(v => _due.All(d => d.Key != v.Key)))
        {
            _due.Add(v);
            added = true;
        }
        if (added) Changed?.Invoke();
    }

    private void OnMintChanged() => _ = TakeAsync(CancellationToken.None);

    public void Dispose() => _mint.Changed -= OnMintChanged;
}
