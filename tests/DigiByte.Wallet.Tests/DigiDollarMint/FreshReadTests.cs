using DigiByte.Web.Services;
using Xunit;

namespace DigiByte.Wallet.Tests.DigiDollarMint;

/// <summary>Spec 016: a page waits for a dashboard read that started after it opened, sharing one already running.</summary>
public class FreshReadTests
{
    private DateTimeOffset _now = new(2026, 12, 8, 9, 0, 0, TimeSpan.Zero);

    private FreshRead NewRead() => new(() => _now);

    [Fact]
    public async Task ACallerDuringARunningReadSharesItInsteadOfBeingDropped()
    {
        var gate = new TaskCompletionSource<bool>();
        var reads = 0;
        var fresh = NewRead();
        var first = fresh.RunAsync(() => { reads++; return gate.Task; });
        var second = fresh.RunAsync(() => { reads++; return Task.FromResult(true); });

        Assert.False(second.IsCompleted); // waits for the running read, not returned at once
        gate.SetResult(true);
        await Task.WhenAll(first, second);
        Assert.Equal(1, reads);
    }

    [Fact]
    public async Task AReadThatStartedBeforeThePageOpenedIsNotFreshEnough_SoOneMoreRuns()
    {
        var fresh = NewRead();
        var gate = new TaskCompletionSource<bool>();
        var reads = 0;
        var old = fresh.RunAsync(() => { reads++; return gate.Task; }); // e.g. the hub's poll, started at 09:00

        _now = _now.AddSeconds(5);
        var opened = _now; // the redeem page opens at 09:00:05
        var wait = fresh.SinceAsync(opened, () => { reads++; return Task.FromResult(true); });
        gate.SetResult(true);
        await old;

        Assert.True(await wait);
        Assert.Equal(2, reads);
        Assert.Equal(opened, fresh.LastGoodStartedAt);
    }

    [Fact]
    public async Task AFreshEnoughReadIsNotRepeated()
    {
        var fresh = NewRead();
        var opened = _now;
        await fresh.RunAsync(() => Task.FromResult(true));

        var reads = 0;
        Assert.True(await fresh.SinceAsync(opened, () => { reads++; return Task.FromResult(true); }));
        Assert.Equal(0, reads);
    }

    [Fact]
    public async Task AFailedReadIsNeverFresh()
    {
        var fresh = NewRead();
        Assert.False(await fresh.SinceAsync(_now, () => Task.FromResult(false)));
        Assert.Null(fresh.LastGoodStartedAt);
    }

    [Fact]
    public async Task ResetForgetsTheLastGoodRead()
    {
        var fresh = NewRead();
        await fresh.RunAsync(() => Task.FromResult(true));
        fresh.Reset();
        Assert.Null(fresh.LastGoodStartedAt);
    }
}
