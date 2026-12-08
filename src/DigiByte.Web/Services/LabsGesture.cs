namespace DigiByte.Web.Services;

/// <summary>
/// Counts taps on the version badge (spec 016 FR-050): seven within three seconds open the labs sheet, and the count starts
/// over once it has opened. No hint anywhere says this exists.
/// </summary>
public sealed class LabsGesture
{
    public const int Taps = 7;

    public static readonly TimeSpan Window = TimeSpan.FromSeconds(3);

    private readonly Func<DateTimeOffset> _now;
    private readonly Queue<DateTimeOffset> _taps = new();

    public LabsGesture(Func<DateTimeOffset>? now = null) => _now = now ?? (() => DateTimeOffset.UtcNow);

    /// <summary>Record a tap; true when this tap completes the gesture.</summary>
    public bool Tap()
    {
        var now = _now();
        _taps.Enqueue(now);
        while (_taps.Count > 0 && now - _taps.Peek() > Window) _taps.Dequeue();
        if (_taps.Count < Taps) return false;
        _taps.Clear();
        return true;
    }
}
