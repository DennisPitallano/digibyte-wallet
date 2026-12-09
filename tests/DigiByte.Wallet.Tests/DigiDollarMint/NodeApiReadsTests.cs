using System.Net;
using System.Text;
using System.Text.Json;
using DigiByte.Wallet.Models;
using DigiByte.Wallet.Services;

namespace DigiByte.Wallet.Tests.DigiDollarMint;

/// <summary>T007: the three mint and redeem reads of <see cref="DigiDollarNodeApiClient"/> (contracts/node-api-client.md).</summary>
public class NodeApiReadsTests
{
    private const string Base = "https://node.example";
    private const string Txid = "aa00000000000000000000000000000000000000000000000000000000000001";

    private sealed record Seen(HttpMethod Method, string PathAndQuery, string? Body);

    private sealed class StubHandler(Func<HttpRequestMessage, string?, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public List<Seen> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            var body = request.Content is null ? null : await request.Content.ReadAsStringAsync(ct);
            Requests.Add(new Seen(request.Method, request.RequestUri!.PathAndQuery, body));
            return respond(request, body);
        }
    }

    private sealed class ThrowingHandler(Exception ex) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) => throw ex;
    }

    private static HttpResponseMessage Json(HttpStatusCode status, string json) =>
        new(status) { Content = new StringContent(json, Encoding.UTF8, "application/json") };

    private static StubHandler Always(HttpStatusCode status, string json) => new((_, _) => Json(status, json));

    private static DigiDollarNodeApiClient Client(HttpMessageHandler h) => new(new HttpClient(h), Base);

    private static string Key(int i) => i.ToString("x").PadLeft(64, '0');

    private static List<string> KeysIn(string body) =>
        JsonDocument.Parse(body).RootElement.GetProperty("ownerKeys").EnumerateArray().Select(e => e.GetString()!).ToList();

    // ---------- estimate ----------

    private const string EstimateJson = """
        { "dd_amount": 10000, "lock_tier": 0, "oracle_price_micro_usd": 7000, "system_health": 300,
          "dca_multiplier": 1.0, "effective_ratio": 1000, "minimum_required_dgb": 142857.14285715,
          "wallet_collateral_dgb": 144285.71428572, "minting_restricted": false, "height": 812 }
        """;

    [Fact]
    public async Task Estimate_SendsAmountAndTierInTheQuery_AndParsesThroughTheSpec015Parser()
    {
        var h = Always(HttpStatusCode.OK, EstimateJson);

        var read = await Client(h).GetCollateralEstimateAsync(10_000, 0, default);

        Assert.True(read.IsOk);
        Assert.Equal(HttpMethod.Get, h.Requests[0].Method);
        Assert.Equal("/api/digidollar/collateral/estimate?amountCents=10000&tier=0", h.Requests[0].PathAndQuery);
        Assert.Equal(10_000, read.Value!.PrincipalCents);
        Assert.Equal(14_285_714_285_715, read.Value.MinimumSats);
        Assert.Equal(14_428_571_428_572, read.Value.WalletSats);
        Assert.Equal(10_000, read.Value.FactorBps);
        Assert.Equal(812, read.Value.Height);
    }

    [Theory]
    [InlineData("""{ "dd_amount": 10000 }""")]
    [InlineData("""{ "dd_amount": "10000", "lock_tier": 0, "oracle_price_micro_usd": 7000, "system_health": 300, "dca_multiplier": 1.0, "effective_ratio": 1000, "minimum_required_dgb": 1, "wallet_collateral_dgb": 1, "minting_restricted": false, "height": 1 }""")]
    [InlineData("not json")]
    public async Task Estimate_WithAMissingOrWrongTypedField_IsMissingField_NeverADefault(string body)
    {
        var read = await Client(Always(HttpStatusCode.OK, body)).GetCollateralEstimateAsync(10_000, 0, default);

        Assert.False(read.IsOk);
        Assert.Null(read.Value);
        Assert.Equal("missing_field", read.Problem);
    }

    // ---------- vaults by owner ----------

    private static string VaultsAnswer(IEnumerable<string> keys, int height) =>
        JsonSerializer.Serialize(new
        {
            height,
            vaults = keys.ToDictionary(k => k, k => k == Key(1)
                ? new object[]
                {
                    new
                    {
                        mintTxid = Txid, collateralVout = 0, collateralSats = 14_428_571_428_572L, principalCents = 10_000L, tier = 0,
                        unlockHeight = 1152, mintHeight = 812, state = "open", blocksToUnlock = 340,
                        redeemTxid = (string?)null, redeemHeight = (int?)null, pendingRedeemTxid = (string?)null,
                    },
                }
                : []),
        });

    [Fact]
    public async Task VaultsByOwner_PostsTheKeysInTheBody_AndParsesEveryField()
    {
        var h = new StubHandler((_, body) => Json(HttpStatusCode.OK, VaultsAnswer(KeysIn(body!), 900)));

        var read = await Client(h).GetVaultsByOwnerAsync([Key(1), Key(2)], default);

        Assert.True(read.IsOk);
        Assert.Equal(HttpMethod.Post, h.Requests[0].Method);
        Assert.Equal("/api/digidollar/vaults/by-owner", h.Requests[0].PathAndQuery);
        Assert.Equal([Key(1), Key(2)], KeysIn(h.Requests[0].Body!));
        Assert.Equal(900, read.Value!.Height);
        Assert.Empty(read.Value.Vaults[Key(2)]);
        var v = Assert.Single(read.Value.Vaults[Key(1)]);
        Assert.Equal(Txid, v.MintTxid);
        Assert.Equal(0, v.CollateralVout);
        Assert.Equal(14_428_571_428_572, v.CollateralSats);
        Assert.Equal(10_000, v.PrincipalCents);
        Assert.Equal(1152, v.UnlockHeight);
        Assert.Equal(812, v.MintHeight);
        Assert.Equal("open", v.State);
        Assert.Equal(340, v.BlocksToUnlock);
        Assert.Null(v.RedeemTxid);
    }

    [Fact]
    public async Task VaultsByOwner_Splits450KeysInto3Calls_MergesTheAnswers_AndKeepsTheHeight_WithNoKeyInAnyUrl()
    {
        var keys = Enumerable.Range(1, 450).Select(Key).ToList();
        var h = new StubHandler((_, body) => Json(HttpStatusCode.OK, VaultsAnswer(KeysIn(body!), 900)));

        var read = await Client(h).GetVaultsByOwnerAsync(keys, default);

        Assert.Equal([200, 200, 50], h.Requests.Select(r => KeysIn(r.Body!).Count));
        Assert.Equal(450, read.Value!.Vaults.Count);
        Assert.Single(read.Value.Vaults[Key(1)]);
        Assert.Equal(900, read.Value.Height);
        Assert.All(h.Requests, r => Assert.DoesNotContain(keys, k => r.PathAndQuery.Contains(k, StringComparison.OrdinalIgnoreCase)));
    }

    [Fact]
    public async Task VaultsByOwner_ASecondBatchDown_IsUnavailable_NotAHalfList()
    {
        var keys = Enumerable.Range(1, 250).Select(Key).ToList();
        var calls = 0;
        var h = new StubHandler((_, body) => ++calls == 1
            ? Json(HttpStatusCode.OK, VaultsAnswer(KeysIn(body!), 900))
            : Json(HttpStatusCode.ServiceUnavailable, """{ "error": "node_not_synced" }"""));

        var read = await Client(h).GetVaultsByOwnerAsync(keys, default);

        Assert.Null(read.Value);
        Assert.Equal(MintUnavailableKind.NodeSyncing, read.Unavailable!.Kind);
    }

    [Theory]
    [InlineData("""{ "vaults": {} }""")]
    [InlineData("""{ "height": 900, "vaults": { "k": [ { "mintTxid": "t", "collateralVout": 0 } ] } }""")]
    [InlineData("""{ "height": 900, "vaults": { "k": [ { "mintTxid": "t", "collateralVout": 0, "collateralSats": 1, "principalCents": 1, "tier": 0, "unlockHeight": 1, "state": "weird", "blocksToUnlock": 0 } ] } }""")]
    [InlineData("not json")]
    public async Task VaultsByOwner_WithAMissingOrWrongField_IsUnreachable(string body)
    {
        var read = await Client(Always(HttpStatusCode.OK, body)).GetVaultsByOwnerAsync([Key(1)], default);

        Assert.Equal(MintUnavailableKind.Unreachable, read.Unavailable!.Kind);
    }

    // ---------- redeem needs ----------

    [Fact]
    public async Task RedeemNeeds_ParsesEveryField()
    {
        var h = Always(HttpStatusCode.OK, $$"""
            { "height": 1200, "mintTxid": "{{Txid}}", "collateralVout": 0, "principalCents": 10000, "unlockHeight": 1152,
              "blocksToUnlock": 0, "canRedeem": true, "reason": null, "health": 4, "errActive": true, "errRatioBps": 8000,
              "requiredBurnCents": 12500, "requiredBurnPer10000": 12500 }
            """);

        var read = await Client(h).GetRedeemNeedsAsync(Txid, 0, default);

        Assert.Equal($"/api/digidollar/vaults/{Txid}/0/redeem-needs", h.Requests[0].PathAndQuery);
        var n = read.Value!;
        Assert.Equal(1200, n.Height);
        Assert.Equal(Txid, n.MintTxid);
        Assert.Equal(10_000, n.PrincipalCents);
        Assert.True(n.CanRedeem);
        Assert.Null(n.Reason);
        Assert.Equal(4, n.Health);
        Assert.True(n.ErrActive);
        Assert.Equal(8000, n.ErrRatioBps);
        Assert.Equal(12_500, n.RequiredBurnCents);
        Assert.Equal(12_500, n.RequiredBurnPer10000);
    }

    [Fact]
    public async Task RedeemNeeds_NotRedeemable_CarriesTheReason()
    {
        var read = await Client(Always(HttpStatusCode.OK, $$"""
            { "height": 1000, "mintTxid": "{{Txid}}", "collateralVout": 0, "principalCents": 10000, "unlockHeight": 1152,
              "blocksToUnlock": 152, "canRedeem": false, "reason": "not_unlocked", "errActive": false }
            """)).GetRedeemNeedsAsync(Txid, 0, default);

        Assert.False(read.Value!.CanRedeem);
        Assert.Equal("not_unlocked", read.Value.Reason);
        Assert.Equal(152, read.Value.BlocksToUnlock);
    }

    [Fact]
    public async Task RedeemNeeds_Redeemable_WithoutTheBurn_IsUnreachable_NotAGuess()
    {
        var read = await Client(Always(HttpStatusCode.OK, $$"""
            { "height": 1200, "mintTxid": "{{Txid}}", "collateralVout": 0, "principalCents": 10000, "unlockHeight": 1152,
              "blocksToUnlock": 0, "canRedeem": true, "health": 300, "errActive": false }
            """)).GetRedeemNeedsAsync(Txid, 0, default);

        Assert.Equal(MintUnavailableKind.Unreachable, read.Unavailable!.Kind);
    }

    [Fact]
    public async Task RedeemNeeds_404VaultNotFound_IsNotMined()
    {
        var read = await Client(Always(HttpStatusCode.NotFound, """{ "error": "vault_not_found" }""")).GetRedeemNeedsAsync(Txid, 0, default);

        Assert.Null(read.Unavailable);
        Assert.Null(read.Value);
        Assert.Equal("vault_not_found", read.Problem);
    }

    // ---------- failure table ----------

    public static TheoryData<int, string, MintUnavailableKind, int?> FailureAnswers => new()
    {
        { 503, """{ "error": "indexer_behind", "detail": { "lagBlocks": 12 } }""", MintUnavailableKind.IndexBehind, 12 },
        { 503, """{ "error": "node_not_synced" }""", MintUnavailableKind.NodeSyncing, null },
        { 503, """{ "error": "digidollar_disabled" }""", MintUnavailableKind.DigiDollarDisabled, null },
        { 503, """{ "error": "digidollar_not_enabled" }""", MintUnavailableKind.DigiDollarDisabled, null },
        // Core's own message, passed through by the node API while no signed oracle price is ready (seen on mainnet 2026-12-09).
        { 503, """{"error":"Waiting for a valid signed oracle quote for the next block. Retry after oracle data is available; see getdigidollarstats.next_block_health.data_error for details.","code":-1}""", MintUnavailableKind.OracleWaiting, null },
        { 503, """{"error":"oracle_quote_pending","detail":{"message":"Waiting for a valid signed oracle quote for the next block."}}""", MintUnavailableKind.OracleWaiting, null },
        { 503, """{ "error": "something_else" }""", MintUnavailableKind.Unreachable, null },
        { 503, "", MintUnavailableKind.Unreachable, null },
        { 502, """{ "error": "node_error" }""", MintUnavailableKind.Unreachable, null },
        { 500, "oops", MintUnavailableKind.Unreachable, null },
    };

    [Theory]
    [MemberData(nameof(FailureAnswers))]
    public async Task EachServerFailure_MapsToItsCause_ForAllThreeReads(int status, string body, MintUnavailableKind kind, int? lag)
    {
        var client = Client(Always((HttpStatusCode)status, body));

        var estimate = await client.GetCollateralEstimateAsync(10_000, 0, default);
        var vaults = await client.GetVaultsByOwnerAsync([Key(1)], default);
        var needs = await client.GetRedeemNeedsAsync(Txid, 0, default);

        foreach (var cause in new[] { estimate.Unavailable, vaults.Unavailable, needs.Unavailable })
        {
            Assert.NotNull(cause);
            Assert.Equal(kind, cause!.Kind);
            Assert.Equal(lag, cause.LagBlocks);
        }
        Assert.Null(estimate.Value);
        Assert.Null(vaults.Value);
        Assert.Null(needs.Value);
    }

    public static TheoryData<Exception> NetworkFailures => new()
    {
        new HttpRequestException("connection refused"),
        new TaskCanceledException("timeout"),
        new InvalidOperationException("The circuit is now open and is not allowing calls."),
    };

    [Theory]
    [MemberData(nameof(NetworkFailures))]
    public async Task ConnectionFailure_Timeout_OrBrokenCircuit_IsUnreachable(Exception ex)
    {
        var client = Client(new ThrowingHandler(ex));

        Assert.Equal(MintUnavailableKind.Unreachable, (await client.GetCollateralEstimateAsync(10_000, 0, default)).Unavailable!.Kind);
        Assert.Equal(MintUnavailableKind.Unreachable, (await client.GetVaultsByOwnerAsync([Key(1)], default)).Unavailable!.Kind);
        Assert.Equal(MintUnavailableKind.Unreachable, (await client.GetRedeemNeedsAsync(Txid, 0, default)).Unavailable!.Kind);
    }

    [Fact]
    public async Task CallerCancellation_PassesThrough()
    {
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            Client(Always(HttpStatusCode.OK, EstimateJson)).GetCollateralEstimateAsync(10_000, 0, cts.Token));
    }

    [Theory]
    [InlineData(400, "invalid_owner_key")]
    [InlineData(413, "too_many_keys")]
    public async Task BadRequestOrTooLarge_IsAClientBug_AndThrows(int status, string code)
    {
        var client = Client(Always((HttpStatusCode)status, $$"""{ "error": "{{code}}" }"""));

        var ex = await Assert.ThrowsAsync<DdApiException>(() => client.GetVaultsByOwnerAsync([Key(1)], default));
        Assert.Equal(code, ex.Code);
        Assert.Equal(status, ex.StatusCode);
        await Assert.ThrowsAsync<DdApiException>(() => client.GetCollateralEstimateAsync(10_000, 0, default));
    }

    [Fact]
    public async Task A404OtherThanVaultNotFound_IsAClientBug()
    {
        var client = Client(Always(HttpStatusCode.NotFound, """{ "error": "no_route" }"""));

        await Assert.ThrowsAsync<DdApiException>(() => client.GetRedeemNeedsAsync(Txid, 0, default));
    }
}
