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
    [InlineData("2027-02-15", null)]
    [InlineData("2029-02-13", "valentine")]
    [InlineData("2029-02-14", "valentine")]
    [InlineData("2029-02-15", "lunar")]
    [InlineData("2029-02-19", "lunar")]
    [InlineData("2029-02-20", null)]
    [InlineData("2026-10-24", null)]
    [InlineData("2026-10-25", "halloween")]
    [InlineData("2026-10-31", "halloween")]
    [InlineData("2026-11-01", null)]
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
    public void Next_FromMidNovember_IsWinterOn1December()
    {
        var next = SeasonCalendar.Next(new DateOnly(2026, 11, 15))!;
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

    [Fact]
    public void Calendar_HasExactlyTheSixSeasons()
    {
        Assert.Equal(["winter", "newyear", "birthday", "lunar", "valentine", "halloween"],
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
