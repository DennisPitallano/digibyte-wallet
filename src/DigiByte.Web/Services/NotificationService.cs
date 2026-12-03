namespace DigiByte.Web.Services;

/// <summary>
/// In-app toast notification system.
/// </summary>
public class NotificationService
{
    private readonly List<ToastNotification> _active = [];

    public IReadOnlyList<ToastNotification> Active => _active;
    public event Action? OnChange;

    /// <param name="onTap">Optional: tapping the message does this and dismisses it (spec 036, FR-012).</param>
    public void Show(string message, ToastType type = ToastType.Info, int durationMs = 3000, Action? onTap = null,
        ToastStyle style = ToastStyle.Default)
    {
        // The same message is never stacked: a repeat while it is still on screen is dropped.
        if (_active.Any(t => t.Message == message && t.Type == type)) return;

        var toast = new ToastNotification
        {
            Id = Guid.NewGuid().ToString("N"),
            Message = message,
            Type = type,
            CreatedAt = DateTime.Now,
            DurationMs = durationMs,
            OnTap = onTap,
            Style = style,
        };

        _active.Add(toast);
        OnChange?.Invoke();

        // A duration of zero or less means the message stays until the person dismisses it.
        if (durationMs <= 0) return;

        _ = Task.Delay(durationMs).ContinueWith(_ =>
        {
            _active.Remove(toast);
            OnChange?.Invoke();
        });
    }

    /// <summary>
    /// A message that stays until it is dismissed, for a failure the person must not miss
    /// (specs/026-multisig-wallet-experience, FR-024).
    /// </summary>
    public void Sticky(string message, ToastType type = ToastType.Error) => Show(message, type, 0);

    /// <param name="style">How it is drawn. <see cref="ToastStyle.Gift"/> unwraps first, so it stays a little longer.</param>
    public void Success(string message, ToastStyle style = ToastStyle.Default) =>
        Show(message, ToastType.Success, style switch { ToastStyle.Gift => 4500, ToastStyle.Default => 3000, _ => 3800 }, style: style);
    public void Error(string message) => Show(message, ToastType.Error, 5000);
    public void Warning(string message) => Show(message, ToastType.Warning, 4000);
    public void Info(string message) => Show(message, ToastType.Info);

    public void Dismiss(string id)
    {
        _active.RemoveAll(t => t.Id == id);
        OnChange?.Invoke();
    }
}

public class ToastNotification
{
    public required string Id { get; init; }
    public required string Message { get; init; }
    public required ToastType Type { get; init; }
    public required DateTime CreatedAt { get; init; }
    public int DurationMs { get; init; } = 3000;

    /// <summary>What tapping the message does, if anything.</summary>
    public Action? OnTap { get; init; }

    public ToastStyle Style { get; init; } = ToastStyle.Default;
}

/// <summary>How a toast is drawn. The message text is the same in every style.</summary>
public enum ToastStyle
{
    Default,
    /// <summary>A wrapped gift that unwraps into the message (spec 037 FR-018, 24–25 December).</summary>
    Gift,
    /// <summary>A rose notice that sends a few hearts floating up (spec 037, Valentine's).</summary>
    Hearts,
    /// <summary>A red envelope that opens with a few gold coins (spec 037, Lunar New Year).</summary>
    Envelope,
    /// <summary>A pumpkin-orange notice with a wrapped sweet for the tick (spec 037, Halloween).</summary>
    Treat,
    /// <summary>A gold notice with a pop of glitter (spec 037, New Year).</summary>
    Glitter,
}

public enum ToastType
{
    Info,
    Success,
    Warning,
    Error
}
