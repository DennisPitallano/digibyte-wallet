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
}
