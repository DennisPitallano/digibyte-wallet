using DigiByte.Web.Services.Seasons;

namespace DigiByte.Wallet.Tests;

/// <summary>Spec 037 FR-019: which one-time moment is due, and the ledger key that makes it play once a year.</summary>
public class SeasonMomentsTests
{
    private static string? Due(string date)
    {
        var today = DateOnly.Parse(date);
        return SeasonMoments.Due(SeasonCalendar.Resolve(today), today);
    }

    [Theory]
    [InlineData("2027-01-01", "newyear:2027")]
    [InlineData("2026-12-31", null)] // New Year's Eve is in the season, but the fireworks wait for 1 January
    [InlineData("2027-01-02", null)]
    public void NewYear_FireworksOnlyOn1January(string date, string? expected) => Assert.Equal(expected, Due(date));

    [Fact]
    public void Lunar_EveryDayOfTheFestival_SharesOneKey_SoItPlaysOnce()
    {
        var run = SeasonCalendar.Resolve(new DateOnly(2027, 2, 7));
        Assert.Equal("lunar", run?.Season.Id);
        var keys = new HashSet<string?>();
        for (var d = run!.Start; d <= run.End; d = d.AddDays(1))
            if (SeasonCalendar.Resolve(d)?.Season.Id == "lunar") keys.Add(SeasonMoments.Due(SeasonCalendar.Resolve(d), d));
        Assert.Equal(["lunar:2027"], keys);
    }

    [Theory]
    [InlineData("2026-12-15")]
    [InlineData("2027-01-10")]
    [InlineData("2027-02-14")]
    [InlineData("2026-10-31")]
    [InlineData("2027-06-01")]
    public void OtherSeasonsAndOrdinaryDays_HaveNoMoment(string date) => Assert.Null(Due(date));

    [Fact]
    public void Kind_IsThePrefix() => Assert.Equal("lunar", SeasonMoments.Kind("lunar:2027"));
}
