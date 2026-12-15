namespace DigiByte.Web.Services;

/// <summary>One step of a guide demonstration: its id (as in <c>?step=</c>), how long it plays, the real screen's name and the caption.</summary>
public sealed record DemoStep(string Id, TimeSpan Duration, string ScreenNameKey, string CaptionKey);

public enum DemoKind { Mint, Redeem }

/// <summary>A demonstration's steps in order (spec 040 data-model "DemoScript").</summary>
public sealed record DemoScript(DemoKind Kind, IReadOnlyList<DemoStep> Steps)
{
    public TimeSpan Total => TimeSpan.FromTicks(Steps.Sum(s => s.Duration.Ticks));

    public int IndexOf(string? id)
    {
        for (var i = 0; i < Steps.Count; i++)
            if (Steps[i].Id == id) return i;
        return -1;
    }
}

/// <summary>
/// The two demonstrations (FR-006, FR-007a): a mint of about a minute and a redeem of about 45 seconds. Each step names the real
/// screen it copies (FR-007), so the words match what the person will see when they do it for real.
/// </summary>
public static class DemoScripts
{
    private static DemoStep Step(string kind, string id, int seconds, string screenKey) =>
        new(id, TimeSpan.FromSeconds(seconds), screenKey, $"dd.guide.{kind}.{id}.caption");

    public static readonly DemoScript Mint = new(DemoKind.Mint,
    [
        Step("mint", "amount", 8, "dd.mint.step.amount"),
        Step("mint", "lock", 10, "dd.mint.step.lock"),
        Step("mint", "review", 12, "dd.mint.step.review"),
        Step("mint", "confirm", 6, "dd.mint.slide"),
        Step("mint", "sealing", 14, "dd.mint.seal.title"),
        Step("mint", "success", 10, "dd.mint.seal.sealed"),
    ]);

    public static readonly DemoScript Redeem = new(DemoKind.Redeem,
    [
        Step("redeem", "ready", 8, "dd.vault.state.ready"),
        Step("redeem", "review", 12, "dd.redeem.title"),
        Step("redeem", "confirm", 6, "dd.redeem.slide"),
        Step("redeem", "opening", 11, "dd.redeem.opening"),
        Step("redeem", "done", 8, "dd.vault.state.redeemed"),
    ]);
}

public enum DemoState { Idle, Playing, Paused, Ended }

/// <summary>What a demonstration step draws: the step, how far through it is (0–1; 1 shows the end state) and the player's state.</summary>
public sealed record DemoFrame(DemoStep Step, double Progress, DemoState State, bool ReducedMotion)
{
    public bool Playing => State == DemoState.Playing && !ReducedMotion;

    /// <summary>Progress mapped onto <paramref name="count"/> equal parts: 0 … count (for "1 → 4" style steps).</summary>
    public int Part(int count) => Math.Clamp((int)Math.Floor(Progress * count + 1e-9), 0, count);
}

/// <summary>
/// Plays a demonstration step by step (spec 040 data-model "DemoPlayer"). Idle → Playing → Paused → Playing → Ended → Replay.
/// Pausing keeps the time left in the step, so Play resumes it. Next and Back stop at the ends and keep the state. Under reduced
/// motion, Play only shows the step: no timer runs, and only Next moves on. The delay and the clock are injectable for tests.
/// </summary>
public sealed class DemoPlayer : IDisposable
{
    private readonly Func<TimeSpan, CancellationToken, Task> _delay;
    private readonly Func<DateTimeOffset> _now;
    private CancellationTokenSource? _run;
    private DateTimeOffset _stepStartedAt;
    private TimeSpan _remainingAtStart;

    public DemoPlayer(DemoScript script, Func<TimeSpan, CancellationToken, Task>? delay = null, Func<DateTimeOffset>? now = null)
    {
        Script = script;
        _delay = delay ?? Task.Delay;
        _now = now ?? (() => DateTimeOffset.UtcNow);
        _remainingAtStart = script.Steps[0].Duration;
    }

    public DemoScript Script { get; }

    public DemoState State { get; private set; } = DemoState.Idle;

    public int Index { get; private set; }

    public DemoStep Step => Script.Steps[Index];

    public bool IsFirst => Index == 0;

    public bool IsLast => Index == Script.Steps.Count - 1;

    /// <summary>Show end states, never run a timer (the person asked the system for less motion).</summary>
    public bool ReducedMotion { get; set; }

    public event Action? Changed;

    /// <summary>The time left in the current step: counting down while playing, held while paused.</summary>
    public TimeSpan Remaining
    {
        get
        {
            if (State != DemoState.Playing || _run is null) return _remainingAtStart;
            var left = _remainingAtStart - (_now() - _stepStartedAt);
            return left > TimeSpan.Zero ? left : TimeSpan.Zero;
        }
    }

    /// <summary>How far through the current step it is, 0–1 (1 under reduced motion and once ended: the end state).</summary>
    public double Progress =>
        ReducedMotion || State == DemoState.Ended ? 1.0
        : Math.Clamp(1 - Remaining.TotalSeconds / Step.Duration.TotalSeconds, 0, 1);

    public void Play()
    {
        if (State == DemoState.Playing) return;
        if (State == DemoState.Ended)
        {
            Replay();
            return;
        }
        State = DemoState.Playing;
        StartTimer();
        Changed?.Invoke();
    }

    public void Pause()
    {
        if (State != DemoState.Playing) return;
        _remainingAtStart = Remaining;
        StopTimer();
        State = DemoState.Paused;
        Changed?.Invoke();
    }

    public void Toggle()
    {
        if (State == DemoState.Playing) Pause();
        else Play();
    }

    public void Replay()
    {
        StopTimer();
        Index = 0;
        _remainingAtStart = Step.Duration;
        State = DemoState.Playing;
        StartTimer();
        Changed?.Invoke();
    }

    /// <summary>
    /// Whether the step on stage may be left forwards (spec 042 FR-011: not while the demonstration's amount is invalid). While it
    /// says no, Next and jumps ahead do nothing and the step's timer stops on it, paused. Back and Replay always work.
    /// </summary>
    public Func<bool>? CanLeave { get; set; }

    private bool Held => CanLeave?.Invoke() == false;

    public void Next()
    {
        if (Held) return;
        MoveTo(Index + 1);
    }

    public void Back()
    {
        if (State == DemoState.Ended)
        {
            StopTimer();
            State = DemoState.Paused;
            Index = Math.Max(0, Index - 1);
            _remainingAtStart = Step.Duration;
            Changed?.Invoke();
            return;
        }
        MoveTo(Index - 1);
    }

    /// <summary>Opens on a step by id (a deep link), paused there unless <paramref name="paused"/> is false. An unknown id does nothing.</summary>
    public void JumpTo(string? stepId, bool paused = true)
    {
        var i = Script.IndexOf(stepId);
        if (i < 0 || i > Index && Held) return;
        StopTimer();
        Index = i;
        _remainingAtStart = Step.Duration;
        State = paused ? DemoState.Paused : DemoState.Playing;
        if (!paused) StartTimer();
        Changed?.Invoke();
    }

    private void MoveTo(int index)
    {
        index = Math.Clamp(index, 0, Script.Steps.Count - 1);
        if (index == Index) return;
        StopTimer();
        Index = index;
        _remainingAtStart = Step.Duration;
        if (State is DemoState.Idle or DemoState.Ended) State = DemoState.Paused;
        if (State == DemoState.Playing) StartTimer();
        Changed?.Invoke();
    }

    private void StartTimer()
    {
        StopTimer();
        if (ReducedMotion) return;
        var run = new CancellationTokenSource();
        _run = run;
        _stepStartedAt = _now();
        _ = RunAsync(_remainingAtStart, run);
    }

    private void StopTimer()
    {
        var run = _run;
        _run = null;
        if (run is null) return;
        run.Cancel();
        run.Dispose();
    }

    private async Task RunAsync(TimeSpan wait, CancellationTokenSource run)
    {
        try
        {
            await _delay(wait, run.Token);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (ObjectDisposedException)
        {
            return;
        }
        if (_run != run) return;
        _run = null;
        run.Dispose();
        if (IsLast)
        {
            _remainingAtStart = TimeSpan.Zero;
            State = DemoState.Ended;
            Changed?.Invoke();
            return;
        }
        if (Held)
        {
            _remainingAtStart = TimeSpan.Zero;
            State = DemoState.Paused;
            Changed?.Invoke();
            return;
        }
        Index++;
        _remainingAtStart = Step.Duration;
        StartTimer();
        Changed?.Invoke();
    }

    public void Dispose() => StopTimer();
}

/// <summary>A vault's life on the guide's timeline (spec 040 data-model "VaultTimelineStage", FR-011).</summary>
public enum VaultTimelineStage { Confirming, Locked, Ready, Opening, Redeemed, Expired }

public static class VaultTimeline
{
    /// <summary>How the vault list draws each stage: the same door state (T039).</summary>
    public static DigiByte.Wallet.Models.VaultState DoorState(VaultTimelineStage stage) => stage switch
    {
        VaultTimelineStage.Confirming => DigiByte.Wallet.Models.VaultState.Pending,
        VaultTimelineStage.Locked => DigiByte.Wallet.Models.VaultState.Open,
        VaultTimelineStage.Ready => DigiByte.Wallet.Models.VaultState.Unlockable,
        VaultTimelineStage.Opening => DigiByte.Wallet.Models.VaultState.RedeemPending,
        VaultTimelineStage.Redeemed => DigiByte.Wallet.Models.VaultState.Redeemed,
        _ => DigiByte.Wallet.Models.VaultState.Expired,
    };

    /// <summary>The state's name, as the vault list words it.</summary>
    public static string NameKey(VaultTimelineStage stage) => stage switch
    {
        VaultTimelineStage.Confirming => "dd.vault.state.pending",
        VaultTimelineStage.Locked => "dd.guide.vault.locked",
        VaultTimelineStage.Ready => "dd.vault.state.ready",
        VaultTimelineStage.Opening => "dd.vault.state.redeeming",
        VaultTimelineStage.Redeemed => "dd.vault.state.redeemed",
        _ => "dd.vault.state.expired",
    };

    /// <summary>Scrubber positions: ten per stage, so the Locked stretch can show the lock filling up.</summary>
    public const int PerStage = 10;

    public static VaultTimelineStage StageAt(int position) =>
        (VaultTimelineStage)Math.Clamp(position / PerStage, 0, (int)VaultTimelineStage.Expired);

    /// <summary>The lock elapsed, 0–100, at a scrubber position (0 before Locked, 100 after).</summary>
    public static int ProgressAt(int position) =>
        Math.Clamp((position - PerStage) * 100 / (PerStage - 1), 0, 100);
}
