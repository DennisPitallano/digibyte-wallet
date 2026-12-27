using System.Net;
using System.Net.Sockets;

namespace DigiByte.Pay.Api.Services.Map;

/// <summary>
/// How much one anonymous visitor may send in an hour (specs/048 research R11). In memory only: who sent something is stored
/// nowhere. Not safe for several threads; its owner uses it under a lock.
/// </summary>
public sealed class VisitorLimit(int perHour)
{
    private static readonly TimeSpan Window = TimeSpan.FromHours(1);
    private readonly Dictionary<string, Queue<DateTimeOffset>> _recent = new(StringComparer.Ordinal);

    /// <summary>How long the visitor has to wait, or null when they may send now.</summary>
    public TimeSpan? WaitFor(string visitor, DateTimeOffset now) =>
        _recent.GetValueOrDefault(Connection(visitor)) is { } mine && Drop(mine, now).Count >= perHour ? mine.Peek() + Window - now : null;

    /// <summary>Counts something that was accepted.</summary>
    public void Count(string visitor, DateTimeOffset now)
    {
        if (_recent.Count > 10_000)
            foreach (var (key, queue) in _recent.ToList())
                if (Drop(queue, now).Count == 0) _recent.Remove(key);
        visitor = Connection(visitor);
        if (!_recent.TryGetValue(visitor, out var mine)) _recent[visitor] = mine = new();
        mine.Enqueue(now);
    }

    private static Queue<DateTimeOffset> Drop(Queue<DateTimeOffset> queue, DateTimeOffset now)
    {
        while (queue.Count > 0 && queue.Peek() + Window <= now) queue.Dequeue();
        return queue;
    }

    /// <summary>One IPv6 connection usually has a whole /64 of addresses to choose from, so those count as one visitor.</summary>
    private static string Connection(string visitor)
    {
        if (!IPAddress.TryParse(visitor[(visitor.StartsWith("visitor:", StringComparison.Ordinal) ? 8 : 0)..], out var address)) return visitor;
        if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
        return address.AddressFamily is AddressFamily.InterNetworkV6 ? Convert.ToHexString(address.GetAddressBytes(), 0, 8) : address.ToString();
    }
}
