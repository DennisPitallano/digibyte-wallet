using System.Net;
using System.Text.Json;
using DigiByte.NodeApi.Services;

namespace DigiByte.NodeApi.Tests;

/// <summary>The last day behind the status page's small lines, and what NodeApi sends compressed.</summary>
public class StatusHistoryTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 29, 12, 0, 0, TimeSpan.Zero);

    private static NodeStatusSnapshot Reading(DateTimeOffset at, string state = NodeStatusSnapshot.Ok, int peers = 8, bool stale = false) => new(
        State: state, Network: "mainnet", NodeVersion: null, RecommendedVersion: null, VersionOk: true, Blocks: 100, Headers: 100, Lag: 0,
        SyncProgress: 1m, Peers: peers, Txindex: true, LastBlockAgeSeconds: Figure<long>.Of(5), MempoolTxCount: Figure<int>.Of(3),
        SizeOnDiskBytes: Figure<long>.Missing, Pruned: false,
        DigiDollar: new DdStatus(true, OraclePriceUsd: Figure<decimal>.Of(0.002175m), OracleStale: stale),
        Build: "test", TakenAt: at, Refreshing: false);

    [Fact]
    public void KeepsADay_OldestFirst_AndSkipsWhatIsNoNews()
    {
        var h = new StatusHistory();
        for (var i = 0; i <= 300; i++) h.Add(Reading(T0 + i * StatusHistory.Every, peers: i));
        var now = T0 + 300 * StatusHistory.Every;
        h.Add(Reading(now, peers: 999)); // the same reading again
        h.Add(Reading(now + StatusHistory.Every, NodeStatusSnapshot.Unreachable));

        var points = h.Points(now);
        Assert.Equal(288, points.Count);
        Assert.Equal(300, points[^1].Peers);
        Assert.Equal(13, points[0].Peers);
        Assert.Equal(0.002175m, points[0].PriceUsd);
        Assert.Equal(3, points[0].Mempool);
        Assert.Empty(h.Points(now + StatusHistory.Keep));
    }

    [Fact]
    public void AnOldPrice_IsLeftOut()
    {
        var h = new StatusHistory();
        h.Add(Reading(T0, stale: true));
        Assert.Null(Assert.Single(h.Points(T0)).PriceUsd);
    }

    [Fact]
    public void SurvivesARestart_AndABrokenFile()
    {
        var path = Path.Combine(Path.GetTempPath(), $"status-history-{Guid.NewGuid():N}.json");
        try
        {
            new StatusHistory(path).Add(Reading(T0));
            Assert.Equal(8, Assert.Single(new StatusHistory(path).Points(T0)).Peers);
            File.WriteAllText(path, "{ not json");
            Assert.Empty(new StatusHistory(path).Points(T0));
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public async Task TheEndpoint_NeedsNoKey_IsNotCached_AndDoesNotAskTheNode()
    {
        await using var h = await NodeApiTestHost.StartAsync();
        var before = h.Node.CallsTo("getmempoolinfo");
        var res = await h.Http.GetAsync("/api/status/history");

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.True(res.Headers.CacheControl?.NoStore);
        var json = JsonDocument.Parse(await res.Content.ReadAsStringAsync()).RootElement;
        Assert.Equal(300, json.GetProperty("everySeconds").GetInt32());
        Assert.Equal(JsonValueKind.Array, json.GetProperty("points").ValueKind);
        Assert.Equal(before, h.Node.CallsTo("getmempoolinfo"));
    }

    private static async Task<HttpResponseMessage> Get(NodeApiTestHost h, string path, string? etag = null)
    {
        var req = new HttpRequestMessage(HttpMethod.Get, path);
        req.Headers.Add("Accept-Encoding", "br, gzip");
        if (etag is not null) req.Headers.TryAddWithoutValidation("If-None-Match", etag);
        return await h.Http.SendAsync(req);
    }

    [Theory]
    [InlineData("/")]
    [InlineData("/vaults")]
    [InlineData("/assets/vaults.js")]
    [InlineData("/assets/app.css")]
    [InlineData("/api/status")]
    [InlineData("/openapi/v1.json")]
    public async Task PagesAndPublicReadings_AreCompressed(string path)
    {
        await using var h = await NodeApiTestHost.StartAsync();
        var res = await Get(h, path);

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Equal(["br"], res.Content.Headers.ContentEncoding);
        Assert.Contains("Accept-Encoding", res.Headers.Vary);
        Assert.Empty((await h.Http.GetAsync(path)).Content.Headers.ContentEncoding); // only when asked for
    }

    [Fact]
    public async Task ACompressedFile_IsMuchSmaller_AndStillAnswersNotModified()
    {
        await using var h = await NodeApiTestHost.StartAsync();
        var plain = (await h.Http.GetByteArrayAsync("/assets/vaults.js")).Length;
        var res = await Get(h, "/assets/vaults.js");
        var small = (await res.Content.ReadAsByteArrayAsync()).Length;

        Assert.True(small < plain / 3, $"{small} of {plain} bytes");
        Assert.NotNull(res.Headers.ETag);
        Assert.Equal(HttpStatusCode.NotModified, (await Get(h, "/assets/vaults.js", res.Headers.ETag!.ToString())).StatusCode);
    }

    [Theory]
    [InlineData("/api/health")]
    [InlineData("/api/wallet/info")]
    public async Task OtherAnswers_AreLeftAsTheyWere(string path)
    {
        await using var h = await NodeApiTestHost.StartAsync();
        Assert.Empty((await Get(h, path)).Content.Headers.ContentEncoding);
    }
}
