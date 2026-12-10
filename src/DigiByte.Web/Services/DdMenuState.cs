using DigiByte.Wallet.Models;
using DigiByte.Wallet.Services.DigiDollarMint;

namespace DigiByte.Web.Services;

/// <summary>The rule for the number on the DigiDollar menu's Vaults (specs/039-digidollar-shell-menu, FR-017).</summary>
public static class DdMenuCount
{
    /// <summary>
    /// This wallet's own vaults ready to redeem: the same vaults as the hub's "ready to redeem" pill. Vaults watched in
    /// DigiByte Core are left out, as they are there: they cannot be redeemed here.
    /// </summary>
    public static int Ready(VaultList list) => list.Vaults.Count(v => v.State == VaultState.Unlockable);
}

/// <summary>
/// How many vaults are ready to redeem, for the DigiDollar menu's Vaults position (spec 039, FR-017). Read from the vault
/// list saved on the device, never from the network, and read again whenever the mint service says it changed, so the
/// number follows a vault turning ready or being redeemed without reopening the app.
/// </summary>
public sealed class DdMenuState : IDisposable
{
    private readonly IDigiDollarMintService _mint;
    private int _version;

    public DdMenuState(IDigiDollarMintService mint)
    {
        _mint = mint;
        _mint.Changed += OnMintChanged;
    }

    /// <summary>Raised when <see cref="Ready"/> changed.</summary>
    public event Action? Changed;

    public int Ready { get; private set; }

    /// <summary>Read the saved vault list again. A failure (locked, no DigiDollar for this wallet) counts nothing.</summary>
    public async Task LoadAsync(CancellationToken ct = default)
    {
        var version = ++_version;
        int ready;
        try { ready = DdMenuCount.Ready(await _mint.GetVaultsAsync(ct)); }
        catch (OperationCanceledException) { throw; }
        catch { ready = 0; }
        if (version != _version || ready == Ready) return;   // a newer read is under way, or nothing changed
        Ready = ready;
        Changed?.Invoke();
    }

    private void OnMintChanged() => _ = LoadAsync();

    public void Dispose() => _mint.Changed -= OnMintChanged;
}
