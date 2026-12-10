using DigiByte.Wallet.Models;
using DigiByte.Wallet.Services.DigiDollarMint;
using DigiByte.Web.Layout;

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

/// <summary>A place in the DigiDollar menu that can be lit.</summary>
public enum DdPlace { None, Overview, Activity, Vaults, Receive }

/// <summary>
/// Which place the DigiDollar menu lights (specs/039-digidollar-shell-menu, FR-006): a place's own screen lights it, and
/// a screen under a place (Send, Mint, Receive while Vaults holds position 4) lights the place it was opened from, given
/// by its <c>from</c> parameter, and Overview otherwise. So there is always one lit place to say where you are.
/// </summary>
public static class DdMenuPlaces
{
    public static DdPlace Current(DdSection section, string? from, bool showVaults) => section switch
    {
        DdSection.Overview => DdPlace.Overview,
        DdSection.Activity => DdPlace.Activity,
        DdSection.Vaults => showVaults ? DdPlace.Vaults : DdPlace.Overview,
        DdSection.Receive when !showVaults => DdPlace.Receive,
        _ => From(from, showVaults),
    };

    /// <summary>
    /// True when the screen is the lit place's own screen (<c>aria-current="page"</c>); false for a screen under it, such
    /// as Send or a vault's page (<c>aria-current="true"</c>), so a screen reader never calls Send "the overview page".
    /// </summary>
    /// <param name="depth">How many parts the address has after the domain: 1 for /digidollar, 2 for /digidollar/activity.</param>
    public static bool IsOwnScreen(DdSection section, int depth, bool showVaults) => depth <= 2 && section switch
    {
        DdSection.Overview or DdSection.Activity => true,
        DdSection.Vaults => showVaults,
        DdSection.Receive => !showVaults,
        _ => false,
    };

    private static DdPlace From(string? from, bool showVaults) => from?.ToLowerInvariant() switch
    {
        "activity" => DdPlace.Activity,
        "vaults" when showVaults => DdPlace.Vaults,
        _ => DdPlace.Overview,
    };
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
