using Microsoft.JSInterop;

namespace DigiByte.Web.Services;

/// <summary>
/// The one-time "New to DigiDollar? Watch a 1-minute demo" offer on the first mint (spec 040 FR-019, T042). The answer is kept
/// in localStorage (<c>dgb-dd-guide-offer</c>: <c>watched</c> or <c>skipped</c>), on this device only. Until it has been read,
/// or if it can't be read, the offer is not shown: a broken store must never nag.
/// </summary>
public sealed class DigiDollarGuideOffer(IJSRuntime js)
{
    public const string StorageKey = "dgb-dd-guide-offer";

    private bool _loaded;
    private string? _answer;

    /// <summary>True only once the store was read and holds no answer.</summary>
    public bool ShouldShow => _loaded && _answer is null;

    /// <summary>The trial mint is itself the first try: it never shows the offer.</summary>
    public bool ShouldShowFor(bool trial) => !trial && ShouldShow;

    public async Task LoadAsync()
    {
        if (_loaded) return;
        try
        {
            var saved = await js.InvokeAsync<string?>("localStorage.getItem", StorageKey);
            _answer = saved is "watched" or "skipped" ? saved : null;
            _loaded = true;
        }
        catch (Exception e) when (e is JSException or InvalidOperationException or TaskCanceledException or JSDisconnectedException)
        {
            _loaded = false;
        }
    }

    public Task MarkWatchedAsync() => SaveAsync("watched");

    public Task MarkSkippedAsync() => SaveAsync("skipped");

    private async Task SaveAsync(string answer)
    {
        _answer = answer;
        try { await js.InvokeVoidAsync("localStorage.setItem", StorageKey, answer); }
        catch (Exception e) when (e is JSException or InvalidOperationException or TaskCanceledException or JSDisconnectedException) { }
    }
}
