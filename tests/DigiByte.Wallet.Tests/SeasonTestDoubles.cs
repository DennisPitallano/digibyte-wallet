using Microsoft.Extensions.Time.Testing;
using Microsoft.JSInterop;

namespace DigiByte.Wallet.Tests;

/// <summary>A fake JS runtime for spec 037 tests: localStorage in a dictionary, and a log of seasonManager calls.</summary>
internal sealed class SeasonFakeJs : IJSRuntime
{
    public Dictionary<string, string> Store { get; }
    public List<string> Applied { get; } = [];
    public bool ThrowOnInvoke { get; set; }

    public SeasonFakeJs(Dictionary<string, string>? seed = null) => Store = seed != null ? new(seed) : new();

    public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args)
    {
        if (ThrowOnInvoke) throw new JSException("storage unavailable");
        switch (identifier)
        {
            case "localStorage.getItem":
                object? value = Store.TryGetValue((string)args![0]!, out var v) ? v : null;
                return new ValueTask<TValue>((TValue)value!);
            case "localStorage.setItem":
                Store[(string)args![0]!] = (string)args[1]!;
                break;
            case "seasonManager.apply":
                Applied.Add((string)args![0]!);
                break;
        }
        return default;
    }

    public ValueTask<TValue> InvokeAsync<TValue>(string identifier, CancellationToken cancellationToken, object?[]? args) =>
        InvokeAsync<TValue>(identifier, args);
}

internal static class SeasonClock
{
    /// <summary>A fake clock showing <paramref name="local"/> as the device's local time (UTC zone, so no shifting).</summary>
    public static FakeTimeProvider At(string local)
    {
        var time = new FakeTimeProvider(new DateTimeOffset(DateTime.Parse(local), TimeSpan.Zero));
        time.SetLocalTimeZone(TimeZoneInfo.Utc);
        return time;
    }
}
