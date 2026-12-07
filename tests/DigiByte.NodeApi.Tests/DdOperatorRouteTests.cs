using System.Net;
using System.Text.Json;

namespace DigiByte.NodeApi.Tests;

/// <summary>Spec 015 T054 (FR-023): the operator mint, redeem and positions routes.</summary>
public class DdOperatorRouteTests
{
    private const string MintBody = "{\"amountCents\":10000,\"tier\":0}";

    [Fact]
    public async Task ConsolidationPending_Is409_NotASuccessfulMint()
    {
        await using var h = await NodeApiTestHost.StartAsync(digiDollar: true);
        h.Node.Results["mintdigidollar"] = new { status = "consolidation_pending", txid = new string('a', 64) };

        var res = await h.SendAsync(HttpMethod.Post, "/api/digidollar/mint", MintBody, key: NodeApiTestHost.OperatorKey);

        Assert.Equal(HttpStatusCode.Conflict, res.StatusCode);
        using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync());
        Assert.Equal("consolidation_pending", doc.RootElement.GetProperty("error").GetString());
        Assert.Equal(new string('a', 64), doc.RootElement.GetProperty("detail").GetProperty("txid").GetString());
    }

    [Fact]
    public async Task ARealMint_StillAnswers200()
    {
        await using var h = await NodeApiTestHost.StartAsync(digiDollar: true);
        h.Node.Results["mintdigidollar"] = new { txid = new string('b', 64), position_id = "p1" };

        var res = await h.SendAsync(HttpMethod.Post, "/api/digidollar/mint", MintBody, key: NodeApiTestHost.OperatorKey);

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
    }

    [Theory]
    [InlineData("expired_mint")]
    [InlineData("abandoned_mint")]
    [InlineData("conflicted_mint")]
    public async Task PositionStates_PassThroughUnchanged(string state)
    {
        await using var h = await NodeApiTestHost.StartAsync(digiDollar: true);
        h.Node.Results["listdigidollarpositions"] = new[] { new { position_id = "p1", status = state } };

        var res = await h.SendAsync(HttpMethod.Get, "/api/digidollar/positions", key: NodeApiTestHost.OperatorKey);

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Contains(state, await res.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task TheMintRoute_StillNeedsTheOperatorKey()
    {
        await using var h = await NodeApiTestHost.StartAsync(digiDollar: true);
        var res = await h.SendAsync(HttpMethod.Post, "/api/digidollar/mint", MintBody);
        Assert.NotEqual(HttpStatusCode.OK, res.StatusCode);
        Assert.Equal(0, h.Node.CallsTo("mintdigidollar"));
    }
}
