using System.Net;
using System.Text;
using System.Text.Json;
using DigiByte.NodeApi.RpcClient;
using Microsoft.Extensions.Logging.Abstractions;

namespace DigiByte.NodeApi.Tests;

/// <summary>
/// Core runs one <c>scantxoutset</c> at a time and refuses a second with "Scan already in progress". Address reads start one
/// each, so the RPC client runs them one at a time, retries when a scan started elsewhere is running, and never holds back
/// an abort or a status call.
/// </summary>
[Collection("ScanGate")] // the gate is per process: these tests must not overlap each other
public class RpcClientScanGateTests
{
    /// <summary>A fake node: answers each call through <paramref name="answer"/>, given the method and its first argument.</summary>
    private sealed class FakeNode(Func<string, string?, Task<(HttpStatusCode, string)>> answer) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            using var doc = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(cancellationToken));
            var method = doc.RootElement.GetProperty("method").GetString()!;
            var ps = doc.RootElement.GetProperty("params");
            var first = ps.GetArrayLength() > 0 && ps[0].ValueKind == JsonValueKind.String ? ps[0].GetString() : null;
            var (status, body) = await answer(method, first);
            return new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        }
    }

    private const string Ok = """{"result":{"success":true,"total_amount":0,"unspents":[]},"error":null,"id":"1"}""";
    private const string Busy = """{"result":null,"error":{"code":-8,"message":"Scan already in progress, use action \"abort\" or \"status\""},"id":"1"}""";

    private static DigiByteRpcClient Client(FakeNode node) =>
        new(new HttpClient(node), new NodeConfig { Host = "127.0.0.1", TestnetPort = 18443, IsTestnet = true, RpcUser = "u", RpcPassword = "p" },
            NullLogger<DigiByteRpcClient>.Instance);

    [Fact]
    public async Task ParallelScans_RunOneAtATime_AndAllSucceed()
    {
        var running = 0;
        var most = 0;
        var node = new FakeNode(async (method, _) =>
        {
            var now = Interlocked.Increment(ref running);
            InterlockedMax(ref most, now);
            await Task.Delay(40);
            Interlocked.Decrement(ref running);
            // A real node refuses a second scan while one runs.
            return now > 1 ? (HttpStatusCode.InternalServerError, Busy) : (HttpStatusCode.OK, Ok);
        });

        var scans = Enumerable.Range(0, 6)
            .Select(_ => Client(node).CallAsync<JsonElement>("scantxoutset", "start", new[] { "addr(x)" }));
        var results = await Task.WhenAll(scans);

        Assert.Equal(1, most);
        Assert.All(results, r => Assert.True(r.GetProperty("success").GetBoolean()));
    }

    [Fact]
    public async Task AScanStartedElsewhere_IsWaitedOut()
    {
        var calls = 0;
        var node = new FakeNode((_, _) => Task.FromResult(Interlocked.Increment(ref calls) <= 2
            ? (HttpStatusCode.InternalServerError, Busy)
            : (HttpStatusCode.OK, Ok)));

        var result = await Client(node).CallAsync<JsonElement>("scantxoutset", "start", new[] { "addr(x)" });

        Assert.True(result.GetProperty("success").GetBoolean());
        Assert.Equal(3, calls);
    }

    [Fact]
    public async Task AnotherError_IsNotRetried()
    {
        var calls = 0;
        var node = new FakeNode((_, _) =>
        {
            Interlocked.Increment(ref calls);
            return Task.FromResult((HttpStatusCode.InternalServerError, """{"result":null,"error":{"code":-5,"message":"Invalid descriptor"},"id":"1"}"""));
        });

        var ex = await Assert.ThrowsAsync<RpcException>(() => Client(node).CallAsync<JsonElement>("scantxoutset", "start", new[] { "bad" }));

        Assert.Equal(-5, ex.Code);
        Assert.Equal(1, calls);
    }

    [Fact]
    public async Task AbortIsNotHeldBehindARunningScan()
    {
        var release = new TaskCompletionSource();
        var node = new FakeNode(async (_, action) =>
        {
            if (action == "start") await release.Task; // the scan runs until it is aborted
            return (HttpStatusCode.OK, Ok);
        });

        var scan = Client(node).CallAsync<JsonElement>("scantxoutset", "start", new[] { "addr(x)" });
        var abort = Client(node).CallAsync<JsonElement>("scantxoutset", "abort");

        Assert.Same(abort, await Task.WhenAny(abort, Task.Delay(2000)));
        release.SetResult();
        await scan;
    }

    private static void InterlockedMax(ref int target, int value)
    {
        int seen;
        while (value > (seen = Volatile.Read(ref target)) && Interlocked.CompareExchange(ref target, value, seen) != seen) { }
    }
}
