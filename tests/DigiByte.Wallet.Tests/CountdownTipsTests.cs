using DigiByte.Web.Services.Seasons;

namespace DigiByte.Wallet.Tests;

/// <summary>Spec 037 US5: the Holiday Security Countdown, one tip a day from 13 to 24 December (FR-022).</summary>
public class CountdownTipsTests
{
    [Theory]
    [InlineData("2026-12-13", 1, 12)]
    [InlineData("2026-12-20", 8, 5)]
    [InlineData("2026-12-24", 12, 1)]
    [InlineData("2031-12-18", 6, 7)]
    public void For_GivesTheDaysTipAndDaysToGo(string date, int tip, int daysToGo) =>
        Assert.Equal((tip, daysToGo), CountdownTips.For(DateOnly.Parse(date)));

    [Theory]
    [InlineData("2026-12-12")]
    [InlineData("2026-12-25")]
    [InlineData("2026-11-13")]
    [InlineData("2027-01-13")]
    public void For_IsNull_OutsideTheCountdown(string date) => Assert.Null(CountdownTips.For(DateOnly.Parse(date)));

    /// <summary>Missed days are never shown later: each date's tip depends on that date alone.</summary>
    [Fact]
    public void For_NeverDependsOnEarlierDays()
    {
        var first = CountdownTips.For(new DateOnly(2026, 12, 20));
        for (var d = new DateOnly(2026, 12, 1); d < new DateOnly(2026, 12, 20); d = d.AddDays(1))
            CountdownTips.For(d);
        Assert.Equal(first, CountdownTips.For(new DateOnly(2026, 12, 20)));
    }

    [Fact]
    public void Count_IsTwelve() => Assert.Equal(12, CountdownTips.Count);
}
