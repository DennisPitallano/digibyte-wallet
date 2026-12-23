using System.Collections.Concurrent;

namespace DigiByte.Pay.Api.Services;

/// <summary>
/// How often anonymous shoppers may start a checkout (specs/045 FR-019, research R4): 5 a minute per visitor and 20 a
/// minute per store. Only accepted input is counted. Also holds the per-store lock under which a checkout's address is
/// chosen. In memory: DigiPay runs one API instance.
/// </summary>
public sealed class StorefrontLimiter(TimeProvider? clock = null)
{
    public const int PerVisitor = 5;
    public const int PerStore = 20;
    private static readonly TimeSpan Window = TimeSpan.FromMinutes(1);

    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private readonly Dictionary<string, Queue<DateTimeOffset>> _recent = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _locks = new(StringComparer.Ordinal);

    public SemaphoreSlim LockFor(string storeId) => _locks.GetOrAdd(storeId, _ => new SemaphoreSlim(1, 1));

    /// <summary>Counts one checkout for this visitor and store, or says how long to wait and counts nothing.</summary>
    public bool TryAcquire(string visitor, string storeId, out TimeSpan retryAfter)
    {
        lock (_recent)
        {
            var now = _clock.GetUtcNow();
            if (_recent.Count > 10_000) Prune(now);
            var byVisitor = QueueFor("visitor|" + visitor, now);
            var byStore = QueueFor("store|" + storeId, now);
            retryAfter = TimeSpan.Zero;
            if (byVisitor.Count >= PerVisitor) retryAfter = byVisitor.Peek() + Window - now;
            if (byStore.Count >= PerStore && byStore.Peek() + Window - now > retryAfter) retryAfter = byStore.Peek() + Window - now;
            if (retryAfter > TimeSpan.Zero) return false;
            byVisitor.Enqueue(now);
            byStore.Enqueue(now);
            return true;
        }
    }

    private Queue<DateTimeOffset> QueueFor(string key, DateTimeOffset now)
    {
        if (!_recent.TryGetValue(key, out var queue)) _recent[key] = queue = new();
        while (queue.Count > 0 && queue.Peek() + Window <= now) queue.Dequeue();
        return queue;
    }

    private void Prune(DateTimeOffset now)
    {
        foreach (var (key, queue) in _recent.ToList())
        {
            while (queue.Count > 0 && queue.Peek() + Window <= now) queue.Dequeue();
            if (queue.Count == 0) _recent.Remove(key);
        }
    }
}
