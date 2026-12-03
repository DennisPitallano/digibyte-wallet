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

    // ── New Year's Eve countdown ──

    private static string? Countdown(string at)
    {
        var now = DateTime.Parse(at, System.Globalization.CultureInfo.InvariantCulture);
        var left = SeasonMoments.NewYearCountdown(SeasonCalendar.Resolve(DateOnly.FromDateTime(now)), now);
        return left is { } l ? SeasonMoments.FormatCountdown(l) : null;
    }

    [Theory]
    [InlineData("2026-12-31T19:59:59", null)]      // not before 20:00
    [InlineData("2026-12-31T20:00:00", "4:00:00")]
    [InlineData("2026-12-31T23:58:30", "0:01:30")]
    [InlineData("2026-12-31T23:59:59.400", "0:00:01")]
    [InlineData("2027-01-01T00:00:00", null)]      // midnight: the fireworks take over
    [InlineData("2026-12-30T21:00:00", null)]      // winter, not New Year's Eve
    public void NewYearCountdown_RunsFrom8pmToMidnight(string at, string? expected) =>
        Assert.Equal(expected, Countdown(at));

    [Fact]
    public void NewYearCountdown_NeedsTheSeasonOn() =>
        Assert.Null(SeasonMoments.NewYearCountdown(null, new DateTime(2026, 12, 31, 22, 0, 0)));
}
