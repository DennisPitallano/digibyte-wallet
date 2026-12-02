using System.Globalization;
using System.Text.Json;
using Microsoft.JSInterop;

namespace DigiByte.Web.Services.Seasons;

/// <summary>
/// Remembers which one-time seasonal moments have played (spec 037 FR-023), such as the New Year fireworks
/// (<c>newyear:{yyyy}</c>) and the birthday confetti (<c>birthday:{yyyy}</c>). Stored on the device only, as a JSON map of
/// key to the local time it played. Keys from earlier years are pruned on load. When storage is blocked, claims last
/// for the session.
/// </summary>
public sealed class MomentLedger
{
    public const string StorageKey = "dgb-season-moments";

    private readonly IJSRuntime _js;
    private readonly Func<DateTime> _now;
    private Dictionary<string, string>? _played;

    public MomentLedger(IJSRuntime js, Func<DateTime> now) => (_js, _now) = (js, now);

    /// <summary>True the first time a key is claimed, false every time after.</summary>
    public async Task<bool> TryClaimAsync(string key)
    {
        var played = await LoadAsync();
        if (played.ContainsKey(key)) return false;
        played[key] = _now().ToString("s", CultureInfo.InvariantCulture);
        await SaveAsync(played);
        return true;
    }

    private async Task<Dictionary<string, string>> LoadAsync()
    {
        if (_played is not null) return _played;
        _played = new();
        string? json = null;
        try { json = await _js.InvokeAsync<string?>("localStorage.getItem", StorageKey); }
        catch { /* storage blocked: start empty, in memory */ }

        if (!string.IsNullOrWhiteSpace(json))
        {
            try
            {
                if (JsonSerializer.Deserialize<Dictionary<string, string>>(json) is { } map) _played = map;
            }
            catch (JsonException) { /* unreadable: treat as empty */ }
        }

        var year = _now().Year;
        var stale = _played.Keys.Where(k => YearOf(k) is { } y && y < year).ToList();
        foreach (var k in stale) _played.Remove(k);
        if (stale.Count > 0) await SaveAsync(_played);
        return _played;
    }

    private static int? YearOf(string key) =>
        key.LastIndexOf(':') is var i and >= 0 && int.TryParse(key[(i + 1)..], out var y) ? y : null;

    private async Task SaveAsync(Dictionary<string, string> played)
    {
        try { await _js.InvokeVoidAsync("localStorage.setItem", StorageKey, JsonSerializer.Serialize(played)); }
        catch { /* storage blocked: the claim lasts for this session */ }
    }
}
