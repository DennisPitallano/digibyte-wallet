namespace DigiByte.Web.Services.Seasons;

/// <summary>
/// Which one-time full-screen moment is due today, if any (spec 037 FR-019). The key goes to the moment ledger, so each
/// moment plays once: New Year's fireworks on 1 January, Lunar New Year's firecrackers on the first visit of the run.
/// </summary>
public static class SeasonMoments
{
    public const string NewYear = "newyear";
    public const string Lunar = "lunar";

    /// <summary>The ledger key for the moment due today, or null. Its prefix (before ':') is the moment's kind.</summary>
    public static string? Due(SeasonOccurrence? run, DateOnly today) => run?.Season.Id switch
    {
        NewYear when today is { Month: 1, Day: 1 } => $"{NewYear}:{today.Year}",
        Lunar when run.Contains(today) => $"{Lunar}:{run.Start.Year}",
        _ => null,
    };

    public static string Kind(string key) => key.Split(':')[0];

    /// <summary>The hour New Year's Eve's countdown appears on Home.</summary>
    public const int CountdownFromHour = 20;

    /// <summary>Time left to midnight from 20:00 on New Year's Eve while the New Year season is on, otherwise null.</summary>
    public static TimeSpan? NewYearCountdown(SeasonOccurrence? run, DateTime now) =>
        run?.Season.Id == NewYear && now is { Month: 12, Day: 31, Hour: >= CountdownFromHour }
            ? new DateTime(now.Year + 1, 1, 1) - now
            : null;

    /// <summary>The countdown as the clock shows it: h:mm:ss, rounded up so it reads 0:00:01 in the last second.</summary>
    public static string FormatCountdown(TimeSpan left)
    {
        var s = (int)Math.Ceiling(left.TotalSeconds);
        return $"{s / 3600}:{s / 60 % 60:00}:{s % 60:00}";
    }
}
