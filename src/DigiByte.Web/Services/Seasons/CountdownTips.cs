namespace DigiByte.Web.Services.Seasons;

/// <summary>
/// The Holiday Security Countdown (spec 037 US5, FR-022): one safety tip a day from 13 to 24 December, in a fixed
/// order. Each day's tip depends on that date alone, so a missed day is never shown later.
/// </summary>
public static class CountdownTips
{
    public const int Count = 12;
    private const int FirstDay = 13;
    private const int ChristmasDay = 25;

    /// <summary>The tip number (1–12, locale key <c>season.countdown.tip{n}</c>) and the days left until 25 December,
    /// or null outside 13–24 December.</summary>
    public static (int Tip, int DaysToGo)? For(DateOnly date) =>
        date is { Month: 12, Day: >= FirstDay and < ChristmasDay }
            ? (date.Day - FirstDay + 1, ChristmasDay - date.Day)
            : null;
}
