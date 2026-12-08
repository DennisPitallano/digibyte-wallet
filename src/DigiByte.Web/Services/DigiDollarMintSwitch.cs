using DigiByte.Wallet.Services.DigiDollarMint;

namespace DigiByte.Web.Services;

/// <summary>
/// Whether this wallet shows minting (spec 016 FR-033, FR-034). Minting is on when the release setting
/// (<c>DigiDollar:MintEnabled</c>) or the wallet's labs flag says so. The Vaults tab also shows with minting off while the
/// wallet has a vault or a mint attempt, so nobody loses sight of locked DGB. Reads only local state; never calls the node.
/// </summary>
public sealed class DigiDollarMintSwitch : IDisposable
{
    private readonly DigiDollarFeatureFlag _flag;
    private readonly IDigiDollarMintService _mint;
    private bool _labs;
    private bool _hasVaults;

    public DigiDollarMintSwitch(DigiDollarFeatureFlag flag, IDigiDollarMintService mint)
    {
        _flag = flag;
        _mint = mint;
        _mint.Changed += OnMintChanged;
    }

    /// <summary>Raised when <see cref="IsMintOn"/> or <see cref="ShowVaults"/> may have changed.</summary>
    public event Action? Changed;

    public bool IsMintOn => _flag.MintEnabled || _labs;

    /// <summary>The release setting alone (the labs sheet says when it already turns minting on).</summary>
    public bool ReleaseOn => _flag.MintEnabled;

    /// <summary>This wallet's labs flag alone.</summary>
    public bool LabsOn => _labs;

    public bool ShowVaults => IsMintOn || _hasVaults;

    /// <summary>
    /// True once the wallet's own flags have been read (or the read failed): until then a page that shows Mint or Vaults waits,
    /// rather than drawing "Mint · Soon" and no Vaults tab for a moment and then switching.
    /// </summary>
    public bool Known { get; private set; }

    /// <summary>Read the labs flag and whether the wallet has any vault or attempt (its local list, no network call).</summary>
    public async Task RefreshAsync(CancellationToken ct = default)
    {
        bool labs, hasVaults;
        try
        {
            labs = await _mint.GetLabsMintEnabledAsync(ct);
            var list = await _mint.GetVaultsAsync(ct);
            // A watched DigiByte Core account shows the Vaults tab too: its vaults are listed there.
            hasVaults = list.Vaults.Count > 0 || list.CoreVaults.Count > 0 || (await _mint.GetCoreWatchesAsync(ct)).Count > 0;
        }
        catch (OperationCanceledException) { throw; }
        catch
        {
            // A DigiDollar failure never breaks a page: keep what we knew, and stop waiting for it.
            if (!Known)
            {
                Known = true;
                Changed?.Invoke();
            }
            return;
        }
        var first = !Known;
        Known = true;
        if (!first && labs == _labs && hasVaults == _hasVaults) return;
        _labs = labs;
        _hasVaults = hasVaults;
        Changed?.Invoke();
    }

    /// <summary>The labs gesture: turn minting on or off for this wallet only.</summary>
    public async Task SetLabsAsync(bool enabled, CancellationToken ct = default)
    {
        await _mint.SetLabsMintEnabledAsync(enabled, ct);
        await RefreshAsync(ct);
    }

    private void OnMintChanged() => _ = RefreshAsync();

    public void Dispose() => _mint.Changed -= OnMintChanged;
}
