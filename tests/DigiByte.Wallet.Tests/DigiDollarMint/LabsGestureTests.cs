using DigiByte.Web.Services;
using Xunit;

namespace DigiByte.Wallet.Tests.DigiDollarMint;

/// <summary>Spec 016 FR-050: seven taps on the version badge within 3 seconds open the labs sheet.</summary>
public class LabsGestureTests
{
    private DateTimeOffset _now = new(2026, 12, 7, 12, 0, 0, TimeSpan.Zero);

    private LabsGesture Gesture() => new(() => _now);

    private static bool TapTimes(LabsGesture g, int count, Action between)
    {
        var opened = false;
        for (var i = 0; i < count; i++)
        {
            opened = g.Tap();
            between();
        }
        return opened;
    }

    [Fact]
    public void SevenTapsWithinThreeSecondsOpen() =>
        Assert.True(TapTimes(Gesture(), 7, () => _now = _now.AddMilliseconds(400)));

    [Fact]
    public void SixTapsDoNotOpen() =>
        Assert.False(TapTimes(Gesture(), 6, () => _now = _now.AddMilliseconds(100)));

    [Fact]
    public void SevenTapsSpreadOverMoreThanThreeSecondsDoNotOpen() =>
        Assert.False(TapTimes(Gesture(), 7, () => _now = _now.AddMilliseconds(600)));

    [Fact]
    public void ASlowStartIsForgivenWhenTheLastSevenAreQuick()
    {
        var g = Gesture();
        g.Tap();
        _now = _now.AddSeconds(10);
        Assert.True(TapTimes(g, 7, () => _now = _now.AddMilliseconds(100)));
    }

    [Fact]
    public void TheCountResetsAfterOpening()
    {
        var g = Gesture();
        Assert.True(TapTimes(g, 7, () => _now = _now.AddMilliseconds(100)));
        Assert.False(TapTimes(g, 6, () => _now = _now.AddMilliseconds(100)));
        Assert.True(g.Tap());
    }
}
