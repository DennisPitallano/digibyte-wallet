namespace DigiByte.Web.Services.Seasons;

/// <summary>
/// The yearly calendar of seasons (spec 037 FR-001, FR-002, FR-004). Pure and device-local: the season is decided
/// from the local date alone, with no server.
/// </summary>
public static class SeasonCalendar
{
    /// <summary>DigiByte's genesis block, 10 January 2014.</summary>
    public static readonly DateOnly Genesis = new(2014, 1, 10);

    /// <summary>
    /// The first day of Lunar New Year, 2027 to 2036, cross-checked against published tables (spec 037 research R12).
    /// A test fails once fewer than two years are left, as a reminder to extend it.
    /// </summary>
    public static readonly IReadOnlyList<DateOnly> LunarNewYear =
    [
        new(2027, 2, 6), new(2028, 1, 26), new(2029, 2, 13), new(2030, 2, 3), new(2031, 1, 23),
        new(2032, 2, 11), new(2033, 1, 31), new(2034, 2, 19), new(2035, 2, 8), new(2036, 1, 28),
    ];

    /// <summary>
    /// The main day of Diwali (Lakshmi Puja), 2026 to 2035, from Drik Panchang and cross-checked against other published
    /// panchangs. The season runs from two days before (Dhanteras) to two days after (Bhai Dooj). A test fails once
    /// fewer than two years are left, as a reminder to extend it.
    /// </summary>
    public static readonly IReadOnlyList<DateOnly> Diwali =
    [
        new(2026, 11, 8), new(2027, 10, 29), new(2028, 10, 17), new(2029, 11, 5), new(2030, 10, 26),
        new(2031, 11, 14), new(2032, 11, 2), new(2033, 10, 22), new(2034, 11, 10), new(2035, 10, 30),
    ];

    /// <summary>The nine seasons, in the order the tests and Settings list them.</summary>
    public static IReadOnlyList<Season> All { get; } =
    [
        new("winter", new FixedSpan(new(12, 1), new(12, 30)), Order: 5, BakuOutfit.Standard, Drop: 1),
        new("newyear", new FixedSpan(new(12, 31), new(1, 2)), Order: 1, BakuOutfit.Standard, Drop: 2),
        new("birthday", new FixedSpan(new(1, 10), new(1, 10)), Order: 0, BakuOutfit.Standard, Drop: 2),
        new("lunar", new TableSpan(LunarNewYear, Days: 15), Order: 3, BakuOutfit.Standard, Drop: 3),
        new("valentine", new FixedSpan(new(2, 12), new(2, 14)), Order: 2, BakuOutfit.Standard, Drop: 3),
        // Good Friday to Easter Monday.
        new("easter", new RuleSpan(y => EasterSunday(y).AddDays(-2), Days: 4), Order: 6, BakuOutfit.Standard, Drop: 4),
        new("halloween", new FixedSpan(new(10, 15), new(10, 31)), Order: 4, BakuOutfit.Standard, Drop: 3),
        // Dhanteras to Bhai Dooj; inside Halloween's run it wins as the shorter season.
        new("diwali", new TableSpan([.. Diwali.Select(d => d.AddDays(-2))], Days: 5), Order: 7, BakuOutfit.Standard, Drop: 4),
        // US Thanksgiving, Thursday to Sunday. In a year it reaches 1 December it wins that day over winter.
        new("thanksgiving", new RuleSpan(ThanksgivingDay, Days: 4), Order: 8, BakuOutfit.Standard, Drop: 4),
    ];

    /// <summary>Easter Sunday in the Gregorian calendar (the anonymous computus, valid for every Gregorian year).</summary>
    public static DateOnly EasterSunday(int year)
    {
        int a = year % 19, b = year / 100, c = year % 100, d = b / 4, e = b % 4;
        int f = (b + 8) / 25, g = (b - f + 1) / 3, h = (19 * a + b - d - g + 15) % 30;
        int i = c / 4, k = c % 4, l = (32 + 2 * e + 2 * i - h - k) % 7, m = (a + 11 * h + 22 * l) / 451;
        int month = (h + l - 7 * m + 114) / 31, day = (h + l - 7 * m + 114) % 31 + 1;
        return new DateOnly(year, month, day);
    }

    /// <summary>US Thanksgiving: the fourth Thursday of November.</summary>
    public static DateOnly ThanksgivingDay(int year)
    {
        var first = new DateOnly(year, 11, 1);
        var toThursday = ((int)DayOfWeek.Thursday - (int)first.DayOfWeek + 7) % 7;
        return first.AddDays(toThursday + 21);
    }

    /// <summary>
    /// The DigiByte logo in the season's costume (images/seasons/{id}/logo.webp), or null for the everyday logo. The
    /// image spans <see cref="LogoFrame"/> ring radii each side of the ring's centre, so hats and scarves fit around it.
    /// New Year's logo shows the year on its scarf, so it is used only for the New Year it names.
    /// </summary>
    public static string? LogoFor(SeasonOccurrence run) => run.Season.Id switch
    {
        "winter" or "birthday" or "lunar" or "valentine" or "easter" or "halloween" or "diwali" or "thanksgiving" => $"{run.Season.ArtFolder}logo.webp",
        "newyear" when NewYearLogoYears.Contains(run.End.Year) => $"{run.Season.ArtFolder}logo-{run.End.Year}.webp",
        _ => null,
    };

    /// <summary>The New Years that have a logo with their year on it (logo-{year}.webp).</summary>
    public static readonly IReadOnlySet<int> NewYearLogoYears = new HashSet<int> { 2027 };

    /// <summary>How far a seasonal logo image reaches around the ring, in ring radii (tools/seasonal-art/import_logos.py).</summary>
    public const double LogoFrame = 1.5;

    private static readonly Dictionary<string, Season> ById = All.ToDictionary(s => s.Id);

    public static Season? Find(string? id) => id is null ? null : ById.GetValueOrDefault(id);

    /// <summary>
    /// The season active on <paramref name="today"/>, or null. When several match, the shortest run wins, then the
    /// lowest <see cref="Season.Order"/> (research R13). One exception: Lunar New Year's Day itself always shows Lunar
    /// New Year, even when Valentine's (shorter) overlaps it, as on 13 February 2029.
    /// </summary>
    public static SeasonOccurrence? Resolve(DateOnly today)
    {
        var matches = All
            .Select(s => s.Span.Containing(today) is { } run ? new SeasonOccurrence(s, run.Start, run.End) : null)
            .OfType<SeasonOccurrence>()
            .ToList();
        return matches.FirstOrDefault(o => o.Season.Id == "lunar" && o.Start == today)
            ?? matches.OrderBy(o => o.Days).ThenBy(o => o.Season.Order).FirstOrDefault();
    }

    /// <summary>The soonest season that starts after <paramref name="today"/>, for the Settings status line (FR-007).</summary>
    public static SeasonOccurrence? Next(DateOnly today) =>
        All.Select(s => s.Span.NextAfter(today) is { } run ? new SeasonOccurrence(s, run.Start, run.End) : null)
            .OfType<SeasonOccurrence>()
            .OrderBy(o => o.Start)
            .ThenBy(o => o.Days)
            .FirstOrDefault();

    /// <summary>Whole years since the genesis block: 13 on 10 January 2027.</summary>
    public static int DigiByteAge(DateOnly today)
    {
        var age = today.Year - Genesis.Year;
        return today < new DateOnly(today.Year, Genesis.Month, Genesis.Day) ? age - 1 : age;
    }
}
