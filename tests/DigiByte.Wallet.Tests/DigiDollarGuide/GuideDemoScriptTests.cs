using System.Text.Json;
using DigiByte.Web.Services;
using Xunit;

namespace DigiByte.Wallet.Tests.DigiDollarGuide;

/// <summary>Spec 040 T006: the two demonstrations' scripts (FR-006, FR-007, FR-007a) and the player's states (data-model "DemoPlayer").</summary>
public class GuideDemoScriptTests
{
    private static Dictionary<string, string> English()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "src", "src.sln"))) dir = dir.Parent;
        var file = Path.Combine(dir!.FullName, "src", "DigiByte.Web", "wwwroot", "locales", "en.json");
        return JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(file))!;
    }

    [Fact]
    public void MintScript_HasTheRealStepsInOrder() =>
        Assert.Equal(["amount", "lock", "review", "confirm", "sealing", "success"], DemoScripts.Mint.Steps.Select(s => s.Id));

    [Fact]
    public void RedeemScript_HasTheRealStepsInOrder() =>
        Assert.Equal(["ready", "review", "confirm", "opening", "done"], DemoScripts.Redeem.Steps.Select(s => s.Id));

    [Fact]
    public void Durations_AreAboutAMinute_AndNoStepIsRushed()
    {
        Assert.InRange(DemoScripts.Mint.Total.TotalSeconds, 50, 70);
        Assert.InRange(DemoScripts.Redeem.Total.TotalSeconds, 35, 55);
        Assert.All(DemoScripts.Mint.Steps.Concat(DemoScripts.Redeem.Steps), s => Assert.True(s.Duration >= TimeSpan.FromSeconds(5), s.Id));
    }

    [Fact]
    public void EveryStep_NamesARealScreen_AndHasACaption()
    {
        var en = English();
        foreach (var s in DemoScripts.Mint.Steps.Concat(DemoScripts.Redeem.Steps))
        {
            Assert.True(en.ContainsKey(s.ScreenNameKey), $"missing screen name key {s.ScreenNameKey}");
            Assert.True(en.ContainsKey(s.CaptionKey), $"missing caption key {s.CaptionKey}");
        }
        Assert.Equal("dd.guide.mint.review.caption", DemoScripts.Mint.Steps[2].CaptionKey);
        Assert.Equal("dd.guide.redeem.opening.caption", DemoScripts.Redeem.Steps[3].CaptionKey);
    }

    /// <summary>A delay the test releases by hand, and a clock it moves by hand.</summary>
    private sealed class FakeTime
    {
        public DateTimeOffset Now = new(2026, 12, 11, 12, 0, 0, TimeSpan.Zero);
        public readonly List<(TimeSpan Wait, TaskCompletionSource Done)> Waits = [];

        public Task Delay(TimeSpan wait, CancellationToken ct)
        {
            var tcs = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            ct.Register(() => tcs.TrySetCanceled());
            Waits.Add((wait, tcs));
            return tcs.Task;
        }

        /// <summary>Let the latest wait finish, as if its time had passed, and wait for the player to move on.</summary>
        public async Task Elapse(DemoPlayer player)
        {
            var (wait, done) = Waits[^1];
            var waits = Waits.Count;
            var moves = 0;
            void Moved() => moves++;
            player.Changed += Moved;
            Now += wait;
            done.TrySetResult();
            for (var i = 0; i < 500 && moves == 0; i++) await Task.Delay(10);
            player.Changed -= Moved;
            Assert.True(moves > 0 || Waits.Count > waits, "the player did not move on");
        }
    }

    private static (DemoPlayer Player, FakeTime Time) NewPlayer()
    {
        var time = new FakeTime();
        return (new DemoPlayer(DemoScripts.Mint, time.Delay, () => time.Now), time);
    }

    [Fact]
    public void StartsIdle_OnTheFirstStep()
    {
        var (p, _) = NewPlayer();
        Assert.Equal(DemoState.Idle, p.State);
        Assert.Equal(0, p.Index);
        Assert.Equal(DemoScripts.Mint.Steps[0].Duration, p.Remaining);
    }

    [Fact]
    public async Task Play_Pause_Play_Ended_Replay()
    {
        var (p, time) = NewPlayer();
        p.Play();
        Assert.Equal(DemoState.Playing, p.State);
        Assert.Equal(TimeSpan.FromSeconds(8), time.Waits[^1].Wait);

        time.Now += TimeSpan.FromSeconds(3);
        p.Pause();
        Assert.Equal(DemoState.Paused, p.State);
        Assert.Equal(TimeSpan.FromSeconds(5), p.Remaining);

        p.Play();
        Assert.Equal(DemoState.Playing, p.State);
        Assert.Equal(TimeSpan.FromSeconds(5), time.Waits[^1].Wait); // resumes, doesn't restart the step

        for (var i = 0; i < DemoScripts.Mint.Steps.Count; i++) await time.Elapse(p);
        Assert.Equal(DemoState.Ended, p.State);
        Assert.Equal(DemoScripts.Mint.Steps.Count - 1, p.Index);

        p.Replay();
        Assert.Equal(DemoState.Playing, p.State);
        Assert.Equal(0, p.Index);
    }

    [Fact]
    public async Task Playing_AdvancesStepByStep()
    {
        var (p, time) = NewPlayer();
        p.Play();
        await time.Elapse(p);
        Assert.Equal(1, p.Index);
        Assert.Equal(TimeSpan.FromSeconds(10), time.Waits[^1].Wait);
        Assert.Equal(DemoState.Playing, p.State);
    }

    [Fact]
    public void NextAndBack_ClampAtTheEnds_AndKeepTheState()
    {
        var (p, time) = NewPlayer();
        p.Back();
        Assert.Equal(0, p.Index);

        p.Play();
        p.Next();
        Assert.Equal(1, p.Index);
        Assert.Equal(DemoState.Playing, p.State);
        Assert.Equal(TimeSpan.FromSeconds(10), time.Waits[^1].Wait); // a fresh timer for the new step

        p.Pause();
        for (var i = 0; i < 10; i++) p.Next();
        Assert.Equal(DemoScripts.Mint.Steps.Count - 1, p.Index);
        Assert.Equal(DemoState.Paused, p.State);
        Assert.Equal(DemoScripts.Mint.Steps[^1].Duration, p.Remaining);

        for (var i = 0; i < 10; i++) p.Back();
        Assert.Equal(0, p.Index);
        Assert.Equal(DemoState.Paused, p.State);
    }

    [Fact]
    public async Task Back_FromEnded_PausesOnThePreviousStep()
    {
        var (p, time) = NewPlayer();
        p.JumpTo("success", paused: false);
        await time.Elapse(p);
        Assert.Equal(DemoState.Ended, p.State);
        p.Back();
        Assert.Equal(DemoState.Paused, p.State);
        Assert.Equal(4, p.Index);
    }

    [Fact]
    public void JumpTo_OpensPausedOnThatStep_AndIgnoresAnUnknownOne()
    {
        var (p, time) = NewPlayer();
        p.JumpTo("review");
        Assert.Equal(2, p.Index);
        Assert.Equal(DemoState.Paused, p.State);
        Assert.Empty(time.Waits);

        p.JumpTo("nope");
        Assert.Equal(2, p.Index);
    }

    [Fact]
    public void ReducedMotion_PlayNeverSchedulesATimer_AndOnlyNextAdvances()
    {
        var (p, time) = NewPlayer();
        p.ReducedMotion = true;
        p.Play();
        Assert.Empty(time.Waits);
        Assert.Equal(0, p.Index);
        p.Next();
        Assert.Equal(1, p.Index);
        Assert.Empty(time.Waits);
        Assert.Equal(1.0, p.Progress);
    }

    [Fact]
    public void Changed_IsRaisedOnEveryMove()
    {
        var (p, _) = NewPlayer();
        var count = 0;
        p.Changed += () => count++;
        p.Play();
        p.Pause();
        p.Next();
        p.Back();
        Assert.Equal(4, count);
    }

    [Fact]
    public void Progress_IsTheShareOfTheStepGone()
    {
        var (p, time) = NewPlayer();
        Assert.Equal(0.0, p.Progress);
        p.Play();
        time.Now += TimeSpan.FromSeconds(4);
        Assert.Equal(0.5, p.Progress, 3);
        p.Pause();
        Assert.Equal(0.5, p.Progress, 3);
    }

    [Fact]
    public void Dispose_StopsTheTimer()
    {
        var (p, time) = NewPlayer();
        p.Play();
        p.Dispose();
        Assert.True(time.Waits[^1].Done.Task.IsCanceled);
    }

    // ---------- spec 042 FR-011: an invalid amount keeps the demonstration on its Amount step ----------

    [Fact]
    public async Task CanLeaveFalse_HoldsTheStep()
    {
        var (p, time) = NewPlayer();
        var ok = false;
        p.CanLeave = () => ok;

        p.Next();
        Assert.Equal(0, p.Index);
        p.JumpTo("review");
        Assert.Equal(0, p.Index);

        p.Play();
        await time.Elapse(p); // the step's time runs out: it stays, paused
        Assert.Equal(0, p.Index);
        Assert.Equal(DemoState.Paused, p.State);

        ok = true;
        p.Next();
        Assert.Equal(1, p.Index);
    }

    [Fact]
    public void CanLeaveFalse_StillAllowsBackAndReplay()
    {
        var (p, _) = NewPlayer();
        p.JumpTo("lock");
        p.CanLeave = () => false;
        p.Back();
        Assert.Equal(0, p.Index);
        p.JumpTo("amount");
        Assert.Equal(0, p.Index);
        p.Replay();
        Assert.Equal(0, p.Index);
        Assert.Equal(DemoState.Playing, p.State);
        p.Dispose();
    }
}
