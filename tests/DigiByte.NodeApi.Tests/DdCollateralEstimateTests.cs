using System.Net;
using System.Text.Json;

namespace DigiByte.NodeApi.Tests;

/// <summary>Spec 015 T052: the collateral estimate route passes Core's answer through and adds the tip height (FR-020, FR-022b).</summary>
public class DdCollateralEstimateTests
{
    private static object CoreEstimate() => new
    {
        minting_restricted = false,
        minting_restricted_reason = "none",
        required_dgb = 158478.60538828m,
        minimum_required_dgb = 158478.60538828m,
        wallet_collateral_dgb = 160063.39144216m,
        collateral_safety_margin_dgb = 1584.78605388m,
        dd_amount = 10000,
        lock_tier = 0,
        lock_days = 0,
        base_ratio = 1000,
        dca_multiplier = 1.0,
        effective_ratio = 1000,
        oracle_price_micro_usd = 6310,
        oracle_price_usd = 0.00631,
        system_health = 200,
        health_tier = "healthy",
        usd_value = 100.0,
    };

    [Fact]
    public async Task PassesCoreThrough_AndAddsTheTipHeight()
    {
        await using var h = await NodeApiTestHost.StartAsync(digiDollar: true);
        h.Node.Results["estimatecollateral"] = CoreEstimate();
        h.Node.Results["getblockcount"] = 4242;

        var res = await h.Http.GetAsync("/api/digidollar/collateral/estimate?amountCents=10000&tier=0");

        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync());
        var root = doc.RootElement;
        Assert.Equal(4242, root.GetProperty("height").GetInt32());
        Assert.False(root.GetProperty("minting_restricted").GetBoolean());
        Assert.Equal("none", root.GetProperty("minting_restricted_reason").GetString());
        Assert.Equal(158478.60538828m, root.GetProperty("minimum_required_dgb").GetDecimal());
        Assert.Equal(160063.39144216m, root.GetProperty("wallet_collateral_dgb").GetDecimal());
        Assert.Equal(6310, root.GetProperty("oracle_price_micro_usd").GetInt64());
        Assert.Equal(200, root.GetProperty("system_health").GetInt32());
        Assert.Equal(1.0, root.GetProperty("dca_multiplier").GetDouble());
        Assert.Equal(1000, root.GetProperty("effective_ratio").GetInt32());
        Assert.True(h.Node.CallsTo("getblockcount") >= 1); // background services also read it
        Assert.Equal(1, h.Node.CallsTo("estimatecollateral"));
    }

    [Fact]
    public async Task WaitingForAnOraclePrice_IsA503WithANamedCode()
    {
        // Core's refusal on mainnet, 2026-12-09, while the next block had no valid signed oracle quote.
        const string core = "Waiting for a valid signed oracle quote for the next block. Retry after oracle data is available; see getdigidollarstats.next_block_health.data_error for details.";
        await using var h = await NodeApiTestHost.StartAsync(digiDollar: true);
        h.Node.Results["getblockcount"] = 4242;
        h.Node.Results["estimatecollateral"] = new StubRpcError(-1, core);

        var res = await h.Http.GetAsync("/api/digidollar/collateral/estimate?amountCents=10000&tier=1");

        Assert.Equal(HttpStatusCode.ServiceUnavailable, res.StatusCode);
        using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync());
        Assert.Equal("oracle_quote_pending", doc.RootElement.GetProperty("error").GetString());
        Assert.Equal(core, doc.RootElement.GetProperty("detail").GetProperty("message").GetString());
    }

    [Fact]
    public async Task AnotherCoreError_StillGoesToTheSharedHandler()
    {
        await using var h = await NodeApiTestHost.StartAsync(digiDollar: true);
        h.Node.Results["getblockcount"] = 4242;
        h.Node.Results["estimatecollateral"] = new StubRpcError(-1, "Cannot connect to the DigiByte node");

        var res = await h.Http.GetAsync("/api/digidollar/collateral/estimate?amountCents=10000&tier=1");

        Assert.Equal(HttpStatusCode.ServiceUnavailable, res.StatusCode);
        using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync());
        Assert.Equal("Cannot connect to the DigiByte node", doc.RootElement.GetProperty("error").GetString());
    }

    [Fact]
    public async Task ARestrictedAnswer_PassesThroughUnchanged()
    {
        await using var h = await NodeApiTestHost.StartAsync(digiDollar: true);
        h.Node.Results["estimatecollateral"] = new { minting_restricted = true, minting_restricted_reason = "oracle_stale", dd_amount = 10000 };

        var res = await h.Http.GetAsync("/api/digidollar/collateral/estimate?amountCents=10000&tier=0");

        using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync());
        Assert.True(doc.RootElement.GetProperty("minting_restricted").GetBoolean());
        Assert.Equal("oracle_stale", doc.RootElement.GetProperty("minting_restricted_reason").GetString());
        Assert.Equal(100, doc.RootElement.GetProperty("height").GetInt32());
    }

    [Fact]
    public async Task BadInput_NeverReachesTheNode()
    {
        await using var h = await NodeApiTestHost.StartAsync(digiDollar: true);
        var before = h.Node.CallsTo("estimatecollateral");
        Assert.Equal(HttpStatusCode.BadRequest, (await h.Http.GetAsync("/api/digidollar/collateral/estimate?amountCents=0&tier=0")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await h.Http.GetAsync("/api/digidollar/collateral/estimate?amountCents=10000&tier=10")).StatusCode);
        Assert.Equal(before, h.Node.CallsTo("estimatecollateral"));
    }
}
