using System.Globalization;
using Microsoft.JSInterop;

namespace DigiByte.Web.Services.Seasons;

/// <summary>
/// Applies the season of the day (spec 037, contracts/season-runtime.md). Reads the user's on/off switch, resolves the
/// season from the device's local date, sets <c>data-season</c> on the page through <c>window.seasonManager</c>, and
/// registers the seasonal Baku notes (greeting and the December security countdown) in the user's language.
/// Never throws to callers: when storage or JS fails, the defaults stay (themes on).
/// </summary>
public sealed class SeasonalThemeService
{
    public const string PreferenceKey = "dgb-seasonal";
    public const string DateOverrideKey = "dgb-season-date-override";

    private readonly IJSRuntime _js;
    private readonly BakuService _baku;
    private readonly TimeProvider _time;
    private readonly Func<string, object[], string> _text;
    private readonly MomentLedger _moments;
#if DEBUG
    private DateTime? _override;
#endif
    private string? _appliedId;
    private DateOnly? _appliedDate;
    private bool _initialized;

    /// <param name="text">Localized text for a key and its arguments; the app passes <c>LocalizationService.T</c>.
    /// Without it the key itself is used, which keeps tests independent of the locale files.</param>
    public SeasonalThemeService(IJSRuntime js, BakuService baku, TimeProvider time,
        Func<string, object[], string>? text = null)
    {
        _js = js;
        _baku = baku;
        _time = time;
        _text = text ?? ((key, args) => args.Length == 0 ? key : $"{key}:{string.Join(',', args)}");
        _moments = new MomentLedger(js, () => Now);
    }

    /// <summary>Raised when <see cref="Enabled"/>, the active season or the day's seasonal notes change.</summary>
    public event Action? OnChanged;

    /// <summary>The user's switch. On unless they turned it off (FR-005).</summary>
    public bool Enabled { get; private set; } = true;

    /// <summary>The device's local time, or the developer's override in Debug builds (research R7).</summary>
#if DEBUG
    public DateTime Now => _override ?? _time.GetLocalNow().DateTime;
#else
    public DateTime Now => _time.GetLocalNow().DateTime;
#endif

    public DateOnly Today => DateOnly.FromDateTime(Now);

    /// <summary>Today's run of the active season, or null when themes are off or no season is on today.</summary>
    public SeasonOccurrence? ActiveRun => Enabled ? SeasonCalendar.Resolve(Today) : null;

    public Season? Active => ActiveRun?.Season;

    /// <summary>The next season to start, for the Settings status line (FR-007).</summary>
    public SeasonOccurrence? Next => SeasonCalendar.Next(Today);

    /// <summary>Christmas Eve and Christmas Day, when received payments arrive gift-wrapped (US4).</summary>
    public bool IsGiftDay => Active?.Id == "winter" && Today is { Month: 12, Day: 24 or 25 };

    /// <summary>How a "payment received" notice looks today: a gift on 24–25 December, gold glitter at New Year and
    /// Diwali, a red envelope at Lunar New Year, hearts at Valentine's and a treat at Halloween. The text never changes.</summary>
    public ToastStyle PaymentToastStyle => IsGiftDay ? ToastStyle.Gift : Active?.Id switch
    {
        "newyear" or "diwali" => ToastStyle.Glitter,
        "lunar" => ToastStyle.Envelope,
        "valentine" => ToastStyle.Hearts,
        "halloween" => ToastStyle.Treat,
        _ => ToastStyle.Default,
    };

    /// <summary>
    /// The seasonal Baku note for Home today, or null. Only while themes are on, a season is active and Baku is at Full.
    /// From 13 to 24 December it is the day's countdown tip (no fallback once dismissed); otherwise the season's greeting
    /// until the user dismisses it.
    /// </summary>
    public string? HomeNoteId
    {
        get
        {
            if (ActiveRun is not { } run || _baku.Mode != BakuMode.Full) return null;
            var id = run.Season.Id == "winter" && CountdownTips.For(Today) is not null
                ? CountdownId(Today)
                : GreetingId(run);
            return _baku.IsDismissed(id) ? null : id;
        }
    }

    /// <summary>
    /// Baku's note on the unlock page: the season's greeting with "Unlock your wallet to continue", or null for the
    /// everyday one. It never needs dismissing, so it is not tied to the Home greeting being dismissed.
    /// </summary>
    /// <summary>The season's costumed DigiByte logo, or null for the everyday one.</summary>
    public string? LogoImage => ActiveRun is { } run ? SeasonCalendar.LogoFor(run) : null;

    public string? UnlockNoteId => ActiveRun is { } run ? UnlockId(run) : null;

    public async Task InitializeAsync()
    {
        if (_initialized) return;
        _initialized = true;
        var saved = await ReadAsync(PreferenceKey);
        Enabled = saved != "off";
#if DEBUG
        if (await ReadAsync(DateOverrideKey) is { } stored && TryParseLocal(stored, out var at)) _override = at;
#endif
        await ApplyAsync();
        OnChanged?.Invoke();
    }

    /// <summary>Turns seasonal themes on or off, saves the choice and applies it at once (FR-006). The appearance
    /// choice (light, dark or system) is never touched (FR-008).</summary>
    public async Task SetEnabledAsync(bool enabled)
    {
        Enabled = enabled;
        await WriteAsync(PreferenceKey, enabled ? "on" : "off");
        await ApplyAsync();
        OnChanged?.Invoke();
    }

    /// <summary>Re-resolves the season, for example at midnight or when the app comes back into view (FR-002).</summary>
    public async Task RefreshAsync()
    {
        if (CurrentId() == _appliedId && Today == _appliedDate) return;
        await ApplyAsync();
        OnChanged?.Invoke();
    }

    [JSInvokable] public Task OnMidnight() => RefreshAsync();

    [JSInvokable] public Task OnVisible() => RefreshAsync();

    /// <summary>Registers the seasonal notes again in the current language. Called when the language changes.</summary>
    public void RefreshText() => RegisterNotes();

    /// <summary>True the first time a one-time moment plays (for example <c>newyear:2027</c>), false afterwards (FR-023).</summary>
    public Task<bool> TryClaimMomentAsync(string key) => _moments.TryClaimAsync(key);

#if DEBUG
    /// <summary>Debug builds only: pretend it is <paramref name="value"/> (an ISO local date-time), or "clear" to stop.</summary>
    public async Task SetDateOverrideAsync(string value)
    {
        if (string.Equals(value, "clear", StringComparison.OrdinalIgnoreCase))
        {
            _override = null;
            try { await _js.InvokeVoidAsync("localStorage.removeItem", DateOverrideKey); } catch { /* ignore */ }
        }
        else if (TryParseLocal(value, out var at))
        {
            _override = at;
            await WriteAsync(DateOverrideKey, value);
        }
        await RefreshAsync();
    }

    private static bool TryParseLocal(string value, out DateTime at) =>
        DateTime.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.None, out at);
#endif

    private string CurrentId() => Active?.Id ?? "";

    private async Task ApplyAsync()
    {
        var id = CurrentId();
        try { await _js.InvokeVoidAsync("seasonManager.apply", id); }
        catch { /* JS not ready or blocked: the everyday look stays */ }
        _appliedId = id;
        _appliedDate = Today;
        RegisterNotes();
    }

    private void RegisterNotes()
    {
        if (ActiveRun is not { } run) return;
        var season = run.Season.Id;
        _baku.Register(new BakuMessage(GreetingId(run), BakuSeverity.Tip, "greeting",
            Text($"season.{season}.greeting.title"), Text($"season.{season}.greeting.body")));
        _baku.Register(new BakuMessage(UnlockId(run), BakuSeverity.Info, "greeting",
            Text($"season.{season}.greeting.title"), Text("season.unlock.body")));

        if (season == "winter" && CountdownTips.For(Today) is { } day)
        {
            var title = day.DaysToGo == 1 ? Text("season.countdown.last") : Text("season.countdown.title", day.DaysToGo);
            _baku.Register(new BakuMessage(CountdownId(Today), BakuSeverity.Tip, "idea", title,
                Text($"season.countdown.tip{day.Tip}")));
        }
    }

    private static string GreetingId(SeasonOccurrence run) => $"season.greeting.{run.Season.Id}.{run.Start.Year}";

    private static string UnlockId(SeasonOccurrence run) => $"season.unlock.{run.Season.Id}.{run.Start.Year}";

    private static string CountdownId(DateOnly day) =>
        $"season.countdown.{day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}";

    private string Text(string key, params object[] args) => _text(key, args);

    private async Task<string?> ReadAsync(string key)
    {
        try { return await _js.InvokeAsync<string?>("localStorage.getItem", key); }
        catch { return null; }
    }

    private async Task WriteAsync(string key, string value)
    {
        try { await _js.InvokeVoidAsync("localStorage.setItem", key, value); }
        catch { /* storage blocked: the choice lasts for this session */ }
    }
}
