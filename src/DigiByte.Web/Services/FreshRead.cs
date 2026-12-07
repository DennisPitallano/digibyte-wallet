namespace DigiByte.Web.Services;

/// <summary>
/// One read at a time, and a way to wait for a result that started no earlier than a given moment. A caller asking while a
/// read is already running shares that read instead of being dropped; <see cref="SinceAsync"/> runs one more read when the
/// last good one started too early (spec 016: "DigiDollar after" and the hub's health must not come from before the page opened).
/// </summary>
public sealed class FreshRead(Func<DateTimeOffset> now)
{
    private Task? _running;

    /// <summary>When the last read that succeeded started; null until one has.</summary>
    public DateTimeOffset? LastGoodStartedAt { get; private set; }

    public bool IsRunning => _running is { IsCompleted: false };

    /// <summary>Start a read, or share the one already running. <paramref name="read"/> returns whether it succeeded.</summary>
    public Task RunAsync(Func<Task<bool>> read)
    {
        if (IsRunning) return _running!;
        var started = now();
        _running = Run();
        return _running;

        async Task Run()
        {
            if (await read()) LastGoodStartedAt = started;
        }
    }

    /// <summary>
    /// Wait for a good read that started at or after <paramref name="since"/>, running one if needed. Returns false when the
    /// read failed (the caller keeps what it had).
    /// </summary>
    public async Task<bool> SinceAsync(DateTimeOffset since, Func<Task<bool>> read)
    {
        if (IsRunning) await _running!;
        if (LastGoodStartedAt >= since) return true;
        await RunAsync(read);
        return LastGoodStartedAt >= since;
    }

    /// <summary>Forget the last result (wallet switched or locked).</summary>
    public void Reset() => LastGoodStartedAt = null;
}
