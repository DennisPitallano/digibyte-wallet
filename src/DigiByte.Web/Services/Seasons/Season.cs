namespace DigiByte.Web.Services.Seasons;

/// <summary>A day of the year, without a year (spec 037 data-model.md).</summary>
public readonly record struct MonthDay(int Month, int Day)
{
    public DateOnly In(int year) => new(year, Month, Day);
}

/// <summary>One run of a season: its first and last day (both inclusive).</summary>
public sealed record SeasonOccurrence(Season Season, DateOnly Start, DateOnly End)
{
    public int Days => End.DayNumber - Start.DayNumber + 1;
    public bool Contains(DateOnly date) => date >= Start && date <= End;
}

/// <summary>When a season runs. A fixed span may cross the new year (31 Dec to 2 Jan).</summary>
public abstract record SeasonSpan
{
    /// <summary>The run that contains <paramref name="date"/>, or null.</summary>
    public abstract (DateOnly Start, DateOnly End)? Containing(DateOnly date);

    /// <summary>The first run that starts after <paramref name="date"/>, or null when none is known.</summary>
    public abstract (DateOnly Start, DateOnly End)? NextAfter(DateOnly date);
}

/// <summary>The same dates every year. <see cref="End"/> earlier than <see cref="Start"/> means it ends next year.</summary>
public sealed record FixedSpan(MonthDay Start, MonthDay End) : SeasonSpan
{
    private bool Wraps => (End.Month, End.Day).CompareTo((Start.Month, Start.Day)) < 0;

    private (DateOnly Start, DateOnly End) For(int year) =>
        (Start.In(year), End.In(Wraps ? year + 1 : year));

    public override (DateOnly Start, DateOnly End)? Containing(DateOnly date)
    {
        foreach (var year in new[] { date.Year - 1, date.Year })
        {
            var run = For(year);
            if (date >= run.Start && date <= run.End) return run;
        }
        return null;
    }

    public override (DateOnly Start, DateOnly End)? NextAfter(DateOnly date)
    {
        foreach (var year in new[] { date.Year, date.Year + 1 })
        {
            var run = For(year);
            if (run.Start > date) return run;
        }
        return null;
    }
}

/// <summary>A season whose first day changes every year (Lunar New Year), from a table. It runs for <see cref="Days"/> days.</summary>
public sealed record TableSpan(IReadOnlyList<DateOnly> Starts, int Days) : SeasonSpan
{
    public int LastYear => Starts.Max(d => d.Year);

    public override (DateOnly Start, DateOnly End)? Containing(DateOnly date)
    {
        foreach (var start in Starts)
        {
            var end = start.AddDays(Days - 1);
            if (date >= start && date <= end) return (start, end);
        }
        return null;
    }

    public override (DateOnly Start, DateOnly End)? NextAfter(DateOnly date)
    {
        var next = Starts.Where(s => s > date).OrderBy(s => s).Cast<DateOnly?>().FirstOrDefault();
        return next is { } s ? (s, s.AddDays(Days - 1)) : null;
    }
}

/// <summary>
/// A season whose first day follows a rule (Easter from the Gregorian computus, US Thanksgiving on the fourth Thursday
/// of November). It runs for <see cref="Days"/> days. Every year has a run, so there is no table to extend.
/// </summary>
public sealed record RuleSpan(Func<int, DateOnly> StartIn, int Days) : SeasonSpan
{
    public override (DateOnly Start, DateOnly End)? Containing(DateOnly date)
    {
        foreach (var year in new[] { date.Year - 1, date.Year })
        {
            var start = StartIn(year);
            var end = start.AddDays(Days - 1);
            if (date >= start && date <= end) return (start, end);
        }
        return null;
    }

    public override (DateOnly Start, DateOnly End)? NextAfter(DateOnly date)
    {
        foreach (var year in new[] { date.Year, date.Year + 1 })
        {
            var start = StartIn(year);
            if (start > date) return (start, start.AddDays(Days - 1));
        }
        return null;
    }
}

/// <summary>
/// A season's costume for Baku: a full costumed image for each pose in <paramref name="FullPoses"/>, re-rendered in his
/// own 3D style (spec 037 FR-015, FR-015a). Any other pose shows his everyday look.
/// </summary>
public sealed record BakuOutfit(IReadOnlySet<string> FullPoses)
{
    /// <summary>The three most-seen poses, which every season costumes.</summary>
    public static readonly BakuOutfit Standard = new(new HashSet<string> { "greeting", "idea", "celebrating" });

    public static readonly BakuOutfit None = new(new HashSet<string>());
}

/// <summary>A named period in the season calendar (spec 037 data-model.md).</summary>
/// <param name="Id">winter, newyear, birthday, lunar, valentine, easter, halloween, diwali or thanksgiving. Used in data-season, art folders and locale keys.</param>
/// <param name="Order">Tie-breaker when seasons overlap: the lower value wins.</param>
/// <param name="Drop">Which release brings it. For tracking only.</param>
public sealed record Season(string Id, SeasonSpan Span, int Order, BakuOutfit Outfit, int Drop)
{
    public string NameKey => $"season.{Id}.name";
    public string ArtFolder => $"images/seasons/{Id}/";

    /// <summary>The costumed image of <paramref name="pose"/>, for a pose in <see cref="BakuOutfit.FullPoses"/>.</summary>
    public string FullImage(string pose) => $"{ArtFolder}baku-{pose}.webp";
}
