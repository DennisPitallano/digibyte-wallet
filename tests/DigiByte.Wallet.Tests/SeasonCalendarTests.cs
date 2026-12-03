using System.Globalization;
using DigiByte.Web.Services.Seasons;

namespace DigiByte.Wallet.Tests;

/// <summary>Spec 037: the season calendar (FR-001, FR-002, FR-004, SC-008).</summary>
public class SeasonCalendarTests
{
    private static string? Active(string date) => SeasonCalendar.Resolve(DateOnly.Parse(date))?.Season.Id;

    [Theory]
    [InlineData("2026-11-30", null)]
    [InlineData("2026-12-01", "winter")]
    [InlineData("2026-12-30", "winter")]
    [InlineData("2026-12-31", "newyear")]
    [InlineData("2027-01-01", "newyear")]
    [InlineData("2027-01-02", "newyear")]
    [InlineData("2027-01-03", null)]
    [InlineData("2027-01-09", null)]
    [InlineData("2027-01-10", "birthday")]
    [InlineData("2027-01-11", null)]
    [InlineData("2027-02-05", null)]
    [InlineData("2027-02-06", "lunar")]
    [InlineData("2027-02-11", "lunar")]
    [InlineData("2027-02-12", "valentine")] // Lunar New Year's last day: the shorter season wins
    [InlineData("2027-02-14", "valentine")]
    [InlineData("2027-02-15", "lunar")]      // Lunar New Year carries on after Valentine's
    [InlineData("2027-02-20", "lunar")]      // 15th day: the Lantern Festival
    [InlineData("2027-02-21", null)]
    [InlineData("2029-02-12", "valentine")]
    [InlineData("2029-02-13", "lunar")]      // Lunar New Year's Day wins over Valentine's
    [InlineData("2029-02-14", "valentine")]
    [InlineData("2029-02-15", "lunar")]
    [InlineData("2029-02-27", "lunar")]
    [InlineData("2029-02-28", null)]
    [InlineData("2026-10-14", null)]
    [InlineData("2026-10-15", "halloween")]
    [InlineData("2026-10-31", "halloween")]
    [InlineData("2026-11-01", null)]
    [InlineData("2027-03-25", null)]
    [InlineData("2027-03-26", "easter")]      // Good Friday
    [InlineData("2027-03-29", "easter")]      // Easter Monday
    [InlineData("2027-03-30", null)]
    [InlineData("2026-11-05", null)]
    [InlineData("2026-11-06", "diwali")]      // Dhanteras, two days before the main day (8 Nov)
    [InlineData("2026-11-10", "diwali")]      // Bhai Dooj
    [InlineData("2026-11-11", null)]
    [InlineData("2027-10-26", "halloween")]
    [InlineData("2027-10-27", "diwali")]      // inside Halloween's run, the shorter Diwali wins
    [InlineData("2027-10-31", "diwali")]
    [InlineData("2026-11-25", null)]
    [InlineData("2026-11-26", "thanksgiving")] // fourth Thursday of November
    [InlineData("2026-11-29", "thanksgiving")]
    [InlineData("2030-12-01", "thanksgiving")] // Thanksgiving 28 Nov 2030 runs into winter's first day
    [InlineData("2030-12-02", "winter")]
    public void Resolve_PicksTheActiveSeason(string date, string? expected) => Assert.Equal(expected, Active(date));

    [Fact]
    public void Resolve_NewYearRun_SpansTheYearBoundary()
    {
        var run = SeasonCalendar.Resolve(new DateOnly(2027, 1, 1))!;
        Assert.Equal(new DateOnly(2026, 12, 31), run.Start);
        Assert.Equal(new DateOnly(2027, 1, 2), run.End);
    }

    [Fact]
    public void Resolve_Winter_EndsOn30December()
    {
        var run = SeasonCalendar.Resolve(new DateOnly(2026, 12, 15))!;
        Assert.Equal(new DateOnly(2026, 12, 30), run.End);
    }

    [Fact]
    public void Resolve_Lunar_Runs15DaysToTheLanternFestival()
    {
        var run = SeasonCalendar.Resolve(new DateOnly(2028, 1, 26))!;
        Assert.Equal("lunar", run.Season.Id);
        Assert.Equal(new DateOnly(2028, 2, 9), run.End);
    }

    /// <summary>Every year in the table, Lunar New Year's Day itself shows Lunar New Year.</summary>
    [Fact]
    public void Resolve_LunarNewYearsDay_IsAlwaysLunar()
    {
        foreach (var day in SeasonCalendar.LunarNewYear)
            Assert.Equal("lunar", Active(day.ToString("yyyy-MM-dd")));
    }

    [Fact]
    public void Next_AfterThanksgiving_IsWinterOn1December()
    {
        var next = SeasonCalendar.Next(new DateOnly(2026, 11, 29))!;
        Assert.Equal("winter", next.Season.Id);
        Assert.Equal(new DateOnly(2026, 12, 1), next.Start);
    }

    [Fact]
    public void Next_AfterNewYear_IsTheBirthday()
    {
        var next = SeasonCalendar.Next(new DateOnly(2027, 1, 3))!;
        Assert.Equal("birthday", next.Season.Id);
        Assert.Equal(new DateOnly(2027, 1, 10), next.Start);
    }

    [Theory]
    [InlineData("2027-01-10", 13)]
    [InlineData("2028-01-10", 14)]
    [InlineData("2027-01-09", 12)]
    public void DigiByteAge_CountsFromTheGenesisBlock(string date, int age) =>
        Assert.Equal(age, SeasonCalendar.DigiByteAge(DateOnly.Parse(date)));

    [Fact]
    public void LunarTable_CoversEveryYearFrom2027To2036()
    {
        var years = SeasonCalendar.LunarNewYear.Select(d => d.Year).ToList();
        Assert.Equal(Enumerable.Range(2027, 10), years);
        Assert.Contains(new DateOnly(2027, 2, 6), SeasonCalendar.LunarNewYear);
        Assert.Contains(new DateOnly(2030, 2, 3), SeasonCalendar.LunarNewYear);
    }

    /// <summary>A reminder to extend the Lunar New Year table before it runs out (research R12).</summary>
    [Fact]
    public void LunarTable_HasAtLeastTwoYearsLeft()
    {
        var lastYear = SeasonCalendar.LunarNewYear.Max(d => d.Year);
        Assert.True(DateTime.Today.Year + 2 <= lastYear, $"Extend SeasonCalendar.LunarNewYear past {lastYear}.");
    }

    [Theory]
    [InlineData(2024, "2024-03-31")]
    [InlineData(2025, "2025-04-20")]
    [InlineData(2026, "2026-04-05")]
    [InlineData(2027, "2027-03-28")]
    [InlineData(2038, "2038-04-25")] // the latest possible date
    [InlineData(2285, "2285-03-22")] // the earliest possible date
    public void EasterSunday_MatchesPublishedDates(int year, string expected) =>
        Assert.Equal(DateOnly.Parse(expected), SeasonCalendar.EasterSunday(year));

    [Theory]
    [InlineData(2026, "2026-11-26")]
    [InlineData(2027, "2027-11-25")]
    [InlineData(2029, "2029-11-22")]
    [InlineData(2030, "2030-11-28")]
    public void ThanksgivingDay_IsTheFourthThursdayOfNovember(int year, string expected) =>
        Assert.Equal(DateOnly.Parse(expected), SeasonCalendar.ThanksgivingDay(year));

    /// <summary>Every year in the table, Diwali's main day shows Diwali, even inside Halloween's run.</summary>
    [Fact]
    public void Resolve_DiwaliMainDay_IsAlwaysDiwali()
    {
        foreach (var day in SeasonCalendar.Diwali)
            Assert.Equal("diwali", Active(day.ToString("yyyy-MM-dd")));
    }

    /// <summary>A reminder to extend the Diwali table before it runs out.</summary>
    [Fact]
    public void DiwaliTable_HasAtLeastTwoYearsLeft()
    {
        var lastYear = SeasonCalendar.Diwali.Max(d => d.Year);
        Assert.True(DateTime.Today.Year + 2 <= lastYear, $"Extend SeasonCalendar.Diwali past {lastYear}.");
    }

    [Theory]
    [InlineData("2026-12-15", "images/seasons/winter/logo.webp")]
    [InlineData("2027-01-01", "images/seasons/newyear/logo-2027.webp")]
    [InlineData("2028-01-01", null)] // the 2027 scarf is not reused for 2028
    [InlineData("2027-01-10", "images/seasons/birthday/logo.webp")]
    [InlineData("2027-02-07", "images/seasons/lunar/logo.webp")]
    [InlineData("2027-02-13", "images/seasons/valentine/logo.webp")]
    [InlineData("2026-10-20", "images/seasons/halloween/logo.webp")]
    [InlineData("2027-03-27", "images/seasons/easter/logo.webp")]
    [InlineData("2026-11-08", "images/seasons/diwali/logo.webp")]
    [InlineData("2026-11-26", "images/seasons/thanksgiving/logo.webp")]
    public void LogoFor_GivesTheCostumedLogo_OnlyWhereOneExists(string date, string? expected)
    {
        var run = SeasonCalendar.Resolve(DateOnly.Parse(date, CultureInfo.InvariantCulture));
        Assert.NotNull(run);
        Assert.Equal(expected, SeasonCalendar.LogoFor(run));
    }

    [Fact]
    public void EverySeasonalLogo_Exists()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "DigiByte.slnx"))) dir = dir.Parent;
        var web = Path.Combine(dir!.FullName, "src", "DigiByte.Web", "wwwroot");
        var logos = SeasonCalendar.All
            .Select(s => SeasonCalendar.LogoFor(new SeasonOccurrence(s, new DateOnly(2026, 12, 31), new DateOnly(2027, 1, 2))))
            .OfType<string>()
            .ToList();
        Assert.Equal(9, logos.Count);
        Assert.All(logos, logo => Assert.True(File.Exists(Path.Combine(web, logo)), logo));
    }

    [Fact]
    public void Calendar_HasExactlyTheNineSeasons()
    {
        Assert.Equal(["winter", "newyear", "birthday", "lunar", "valentine", "easter", "halloween", "diwali", "thanksgiving"],
            SeasonCalendar.All.Select(s => s.Id));
        Assert.Equal(SeasonCalendar.All.Count, SeasonCalendar.All.Select(s => s.Order).Distinct().Count());
    }

    [Fact]
    public void Find_ReturnsSeasonById_OrNull()
    {
        Assert.Equal("winter", SeasonCalendar.Find("winter")!.Id);
        Assert.Null(SeasonCalendar.Find("spring"));
    }
}
