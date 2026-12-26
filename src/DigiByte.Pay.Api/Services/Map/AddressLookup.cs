using System.Globalization;
using System.Text.Json;

namespace DigiByte.Pay.Api.Services.Map;

public sealed record FoundAddress(string Label, string Area, double Lat, double Lon, string Country, string? Tz);

public enum AddressLookupStatus { Ok, Unavailable, TooMany }

/// <summary>
/// Finds the place of a typed address with OpenStreetMap's Nominatim (specs/048 research R5), only when someone presses the
/// button. Off unless <c>DigiPay:AddressLookupUrl</c> is set: the public server's usage policy
/// (https://operations.osmfoundation.org/policies/nominatim/) asks whoever runs the app to decide that knowingly. It allows one
/// request a second for all of DigiPay together, wants answers kept, and forbids searching while typing.
/// Only the typed text is sent, and it is never logged.
/// </summary>
public sealed class AddressLookup(IHttpClientFactory http, IConfiguration configuration, PlaceIndex places, ILogger<AddressLookup> log, TimeProvider? clock = null)
{
    public const string SettingName = "DigiPay:AddressLookupUrl";
    public const string HttpClientName = "AddressLookup";
    public const string UserAgent = "DigiPay/1.0 (+https://pay.dgbwallet.app)";
    public const int MinQuery = 3, MaxQuery = 200, MaxResults = 5, PerMinute = 10;
    private const int MaxKept = 1_000;
    private static readonly TimeSpan Gap = TimeSpan.FromSeconds(1), Kept = TimeSpan.FromDays(30), LongestWait = TimeSpan.FromSeconds(8);

    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private readonly Uri? _server = ServerFrom(configuration[SettingName]);
    private readonly SemaphoreSlim _oneAtATime = new(1, 1);
    private readonly Dictionary<string, (DateTimeOffset Until, IReadOnlyList<FoundAddress> Found)> _kept = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Queue<DateTimeOffset>> _recent = new(StringComparer.Ordinal);
    private long _lastRequest;

    public bool IsOn => _server is not null;

    private static Uri? ServerFrom(string? setting) =>
        Uri.TryCreate(setting?.Trim(), UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttps || (uri.Scheme == Uri.UriSchemeHttp && uri.IsLoopback))
            ? new Uri(uri.GetLeftPart(UriPartial.Path).TrimEnd('/') + "/") : null;

    public async Task<(AddressLookupStatus Status, IReadOnlyList<FoundAddress> Found)> FindAsync(string merchantId, string query, CancellationToken ct)
    {
        if (_server is null) return (AddressLookupStatus.Unavailable, []);
        if (!TryCount(merchantId)) return (AddressLookupStatus.TooMany, []);

        var key = string.Join(' ', query.ToLowerInvariant().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (Remembered(key) is { } known) return (AddressLookupStatus.Ok, known);

        if (!await _oneAtATime.WaitAsync(LongestWait, ct)) return (AddressLookupStatus.Unavailable, []);
        try
        {
            if (Remembered(key) is { } justFound) return (AddressLookupStatus.Ok, justFound);
            var wait = Gap - TimeProvider.System.GetElapsedTime(_lastRequest);
            if (_lastRequest != 0 && wait > TimeSpan.Zero) await Task.Delay(wait, ct);
            try
            {
                var found = await AskAsync(query.Trim(), ct);
                Remember(key, found);
                return (AddressLookupStatus.Ok, found);
            }
            catch (Exception ex) when (ex is HttpRequestException or JsonException or InvalidOperationException or FormatException
                                       || (ex is OperationCanceledException && !ct.IsCancellationRequested))
            {
                // The type only: messages can hold the address that was asked for.
                log.LogWarning("The address lookup failed: {Error}", ex.GetType().Name);
                return (AddressLookupStatus.Unavailable, []);
            }
            finally { _lastRequest = TimeProvider.System.GetTimestamp(); }
        }
        finally { _oneAtATime.Release(); }
    }

    private async Task<IReadOnlyList<FoundAddress>> AskAsync(string query, CancellationToken ct)
    {
        using var client = http.CreateClient(HttpClientName);
        using var response = await client.GetAsync(new Uri(_server!, $"search?format=jsonv2&limit={MaxResults}&q={Uri.EscapeDataString(query)}"), ct);
        response.EnsureSuccessStatusCode();
        using var json = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(ct), cancellationToken: ct);
        var found = new List<FoundAddress>();
        foreach (var item in json.RootElement.EnumerateArray().Take(MaxResults))
        {
            var lat = double.Parse(item.GetProperty("lat").GetString()!, CultureInfo.InvariantCulture);
            var lon = double.Parse(item.GetProperty("lon").GetString()!, CultureInfo.InvariantCulture);
            var label = item.GetProperty("display_name").GetString() ?? "";
            if (label.Length == 0 || !MapListingRules.IsPoint(lat, lon)) continue;
            var near = places.Nearest(lat, lon);
            found.Add(new(label.Length <= MapListingRules.MaxAddress ? label : label[..MapListingRules.MaxAddress].TrimEnd(),
                MapArea.NameOf(near), Math.Round(lat, 5), Math.Round(lon, 5), near.Country, near.TimeZone));
        }
        return found;
    }

    private bool TryCount(string merchantId)
    {
        lock (_recent)
        {
            var now = _clock.GetUtcNow();
            foreach (var (id, times) in _recent.ToList())
            {
                while (times.Count > 0 && times.Peek() + TimeSpan.FromMinutes(1) <= now) times.Dequeue();
                if (times.Count == 0) _recent.Remove(id);
            }
            if (!_recent.TryGetValue(merchantId, out var mine)) _recent[merchantId] = mine = new();
            if (mine.Count >= PerMinute) return false;
            mine.Enqueue(now);
            return true;
        }
    }

    private IReadOnlyList<FoundAddress>? Remembered(string key)
    {
        lock (_kept) return _kept.TryGetValue(key, out var kept) && kept.Until > _clock.GetUtcNow() ? kept.Found : null;
    }

    private void Remember(string key, IReadOnlyList<FoundAddress> found)
    {
        lock (_kept)
        {
            if (_kept.Count >= MaxKept) _kept.Remove(_kept.MinBy(k => k.Value.Until).Key);
            _kept[key] = (_clock.GetUtcNow() + Kept, found);
        }
    }
}
