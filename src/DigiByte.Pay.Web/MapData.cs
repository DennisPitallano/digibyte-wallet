using System.IO.Compression;
using System.Net;
using System.Text.Json;
using DigiByte.Pay.Web.Components.Shared.Ui;

namespace DigiByte.Pay.Web;

/// <summary>The public list of the merchant map as last read from the API, compressed once for everyone.</summary>
public sealed record MapListCopy(byte[] Json, byte[] Brotli, byte[] Gzip, string ETag, int Stores, int Countries);

/// <summary>
/// What Pay.Web keeps of the public merchant map (specs/048): whether it is open, and its list, each for a minute. Shared by the
/// menu, the home page, the map page and its data routes.
/// </summary>
public sealed class MapData(IHttpClientFactory http, IConfiguration configuration, ILogger<MapData> log, TimeProvider? clock = null)
{
    public const string ApiPath = "/v1/pay/public/map";
    private static readonly TimeSpan MaxAge = TimeSpan.FromMinutes(1);
    // The menu is on every page: a slow API must not hold those up.
    private static readonly TimeSpan StatusTimeout = TimeSpan.FromSeconds(2);

    // One request reads the list for everyone who waits, so it may not hang.
    private static readonly TimeSpan ListTimeout = TimeSpan.FromSeconds(10);

    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private readonly SemaphoreSlim _readingStatus = new(1, 1), _readingList = new(1, 1);
    private Kept<bool>? _open;
    private Kept<MapListCopy>? _list;

    private sealed record Kept<T>(T Value, long At);
    private sealed record Status(bool Open);

    private bool IsFresh<T>(Kept<T>? kept) => kept is not null && _clock.GetElapsedTime(kept.At) < MaxAge;

    /// <summary>Whether visitors may see the map. False when that can't be read, so nothing links to it then (FR-039).</summary>
    public async Task<bool> IsOpenAsync()
    {
        if (IsFresh(_open)) return _open!.Value;
        // While one visitor's page asks again, the others use the last answer.
        if (!await _readingStatus.WaitAsync(_open is null ? StatusTimeout : TimeSpan.Zero)) return _open?.Value ?? false;
        try
        {
            if (IsFresh(_open)) return _open!.Value;
            var open = false;
            try
            {
                using var timeout = new CancellationTokenSource(StatusTimeout);
                open = (await http.CreateClient("PayApi").GetFromJsonAsync<Status>($"{ApiPath}/status", timeout.Token))?.Open ?? false;
            }
            catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or JsonException)
            {
                log.LogWarning("Whether the merchant map is open couldn't be read: {Error}", ex.GetType().Name);
            }
            _open = new(open, _clock.GetTimestamp());
            return open;
        }
        finally { _readingStatus.Release(); }
    }

    /// <summary>The public list, or the status the API refused it with (404 while the map is closed).</summary>
    public async Task<(MapListCopy? List, HttpStatusCode Status)> GetListAsync(string? visitorAddress, CancellationToken ct)
    {
        if (IsFresh(_list)) return (_list!.Value, HttpStatusCode.OK);
        await _readingList.WaitAsync(ct);
        try
        {
            if (IsFresh(_list)) return (_list!.Value, HttpStatusCode.OK);
            using var request = new HttpRequestMessage(HttpMethod.Get, $"{ApiPath}/listings");
            VisitorHeaders.Add(request, configuration, visitorAddress);
            if (_list is { } old) request.Headers.TryAddWithoutValidation("If-None-Match", old.Value.ETag);
            var at = _clock.GetTimestamp();
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(ListTimeout);
            using var response = await http.CreateClient("PayApi").SendAsync(request, timeout.Token);
            if (response.StatusCode == HttpStatusCode.NotModified && _list is not null) _list = _list with { At = at };
            else if (!response.IsSuccessStatusCode) return (null, response.StatusCode);
            else _list = new(Pack(await response.Content.ReadAsByteArrayAsync(ct), response.Headers.ETag?.Tag ?? ""), at);
            return (_list.Value, HttpStatusCode.OK);
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException || (ex is OperationCanceledException && !ct.IsCancellationRequested))
        {
            log.LogWarning("The merchant map's list couldn't be read: {Error}", ex.GetType().Name);
            return (null, HttpStatusCode.BadGateway);
        }
        finally { _readingList.Release(); }
    }

    private static MapListCopy Pack(byte[] json, string etag)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        return new(json, Compress(json, s => new BrotliStream(s, CompressionLevel.Optimal)), Compress(json, s => new GZipStream(s, CompressionLevel.Optimal)), etag,
            root.GetProperty("stores").GetInt32(), root.GetProperty("countries").GetInt32());
    }

    private static byte[] Compress(byte[] data, Func<Stream, Stream> with)
    {
        using var packed = new MemoryStream();
        using (var stream = with(packed)) stream.Write(data);
        return packed.ToArray();
    }
}
