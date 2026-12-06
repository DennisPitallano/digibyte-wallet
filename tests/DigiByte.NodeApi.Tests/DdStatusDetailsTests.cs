using System.Text.Json;
using DigiByte.NodeApi.Services;

namespace DigiByte.NodeApi.Tests;

/// <summary>specs/038: the DigiDollar detail on the status page, read from the node's real (mainnet, 2026-12) answers.</summary>
public class DdStatusDetailsTests
{
    private static JsonElement J(string json) => JsonDocument.Parse(json).RootElement.Clone();

    internal const string Stats = """
        {"health_percentage":189,"health_status":"healthy","total_collateral_dgb":259927555.64945989,"total_dd_supply":32589076,
         "oracle_price_micro_usd":2377,"is_emergency":false,"system_collateral_ratio":189,"active_positions":661,
         "dca_tier":{"min_collateral":150,"multiplier":1,"status":"healthy"}}
        """;

    internal const string Protection = """
        {"oracle":{"available":true,"status":"available","minting_restricted":false,"minting_restricted_reason":"none"},
         "dca":{"active":true,"current_multiplier":1,"tier":"healthy","system_health":189,"trend":"stable"},
         "err":{"active":false,"threshold":100,"current_ratio":189,"status":"normal"},
         "volatility":{"minting_restricted":false,"rejection_reason":"none","current_volatility":0.37,"protection_threshold":20},
         "overall":{"status":"secure","active_protections":["dca"],"warnings":[]}}
        """;

    internal const string Oracles = """
        [{"oracle_id":1,"name":"Green Candle","pubkey":"02615653c7883eadb97f5625b0e7fecc960094b9d33a1e281c3a6dfbaa47d529ef",
          "endpoint":"oracle2.example.org:12024","is_active":true,"total_oracle_slots":35,"consensus_threshold":7,
          "last_price_micro_usd":0,"last_price_usd":0,"last_update":0,"status":"no_data",
          "heartbeat_status":"fresh","heartbeat_age_seconds":46,"software_version":"v9.26.6"},
         {"oracle_id":0,"name":"DigiByte.Io Oracle","pubkey":"0345c1c7aeb4559f1b79629e0de36fb101cf279a07c5853e305240233e6945882e",
          "endpoint":"oracle1.example.org:12024","is_active":true,"total_oracle_slots":35,"consensus_threshold":7,
          "last_price_micro_usd":2378,"last_price_usd":0.002378,"last_update":1796592172,"status":"reporting",
          "heartbeat_status":"fresh","heartbeat_age_seconds":84,"software_version":"v9.26.7"},
         {"oracle_id":32,"name":"3DogsKanab","endpoint":"oracle32.example.org:12024","last_price_usd":0,"last_update":0,
          "status":"no_data","heartbeat_status":"stale","heartbeat_age_seconds":141751,"software_version":"v9.26.6"}]
        """;

    internal const string Price = """{"price_usd":0.002377,"last_update_height":24690863,"last_update_time":1796592175,"validity_blocks":20,"is_stale":false}""";

    internal const string Deployment = """{"enabled":true,"oracle_consensus_required":7,"oracle_total_slots":35}""";

    [Fact]
    public void System_IsReadFromTheStats()
    {
        var s = DdStatusDetails.ReadSystem(J(Stats))!;

        Assert.Equal(189, s.HealthPercent);
        Assert.Equal("healthy", s.HealthStatus);
        Assert.Equal(32_589_076, s.SupplyCents);
        Assert.Equal(259927555.64945989m, s.CollateralDgb);
        Assert.Equal(661, s.Positions);
    }

    [Fact]
    public void Protection_IsReadFromTheProtectionStatus()
    {
        var p = DdStatusDetails.ReadProtection(J(Protection))!;

        Assert.Equal("secure", p.Overall);
        Assert.Equal(1m, p.DcaMultiplier);
        Assert.Equal("healthy", p.DcaTier);
        Assert.False(p.ErrActive);
        Assert.Equal(0.37m, p.VolatilityPercent);
        Assert.Equal(20m, p.VolatilityLimitPercent);
        Assert.False(p.MintingRestricted);
        Assert.Null(p.RestrictedReason); // "none" is no reason
    }

    [Fact]
    public void Protection_MintingRestricted_WhenEitherPartSaysSo_WithTheReason()
    {
        var p = DdStatusDetails.ReadProtection(J("""
            {"oracle":{"minting_restricted":false},"volatility":{"minting_restricted":true,"rejection_reason":"price_deviation"}}
            """))!;

        Assert.True(p.MintingRestricted);
        Assert.Equal("price_deviation", p.RestrictedReason);
        Assert.Null(p.Overall);
    }

    [Fact]
    public void Oracles_AreCountedSortedAndReadable()
    {
        var o = DdStatusDetails.ReadOracles(J(Oracles), J(Price), J(Deployment), nowUnixSeconds: 1796592272)!;

        Assert.Equal(35, o.Total);
        Assert.Equal(7, o.Required);
        Assert.Equal(1, o.Reporting);
        Assert.Equal(2, o.Online);
        Assert.Equal(24690863, o.PriceHeight);
        Assert.Equal(20, o.ValidityBlocks);
        Assert.Equal([0, 1, 32], o.List.Select(x => x.Id));

        var reporting = o.List[0];
        Assert.Equal("DigiByte.Io Oracle", reporting.Name);
        Assert.Equal(0.002378m, reporting.PriceUsd);
        Assert.Equal(100, reporting.UpdatedAgeSeconds);
        Assert.Equal("v9.26.7", reporting.Version);

        var silent = o.List[1];
        Assert.Null(silent.PriceUsd); // 0 means no price yet
        Assert.Null(silent.UpdatedAgeSeconds);
        Assert.Equal("fresh", silent.Heartbeat);
    }

    [Fact]
    public void Oracles_WithoutDeploymentInfo_FallBackToTheOraclesOwnCounts()
    {
        var o = DdStatusDetails.ReadOracles(J(Oracles), default, default, 1796592272)!;

        Assert.Equal(7, o.Required);
        Assert.Equal(35, o.Total);
        Assert.Null(o.PriceHeight);
    }

    [Fact]
    public void Oracles_LeaveOutEndpointsAndKeys()
    {
        var o = DdStatusDetails.ReadOracles(J(Oracles), J(Price), J(Deployment), 1796592272);
        var json = JsonSerializer.Serialize(o);

        Assert.DoesNotContain("example.org", json);
        Assert.DoesNotContain("0345c1c7", json);
        Assert.DoesNotContain("12024", json);
    }

    [Theory]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("\"oops\"")]
    public void WrongShapes_GiveNothing_NotAnError(string json)
    {
        var e = J(json);

        Assert.Null(DdStatusDetails.ReadSystem(e));
        Assert.Null(DdStatusDetails.ReadProtection(e));
        if (e.ValueKind != JsonValueKind.Array) Assert.Null(DdStatusDetails.ReadOracles(e, default, default, 0));
    }

    [Fact]
    public void OddFieldTypes_AreSkipped()
    {
        var s = DdStatusDetails.ReadSystem(J("""{"health_percentage":"189","total_dd_supply":"x","active_positions":1.5}"""))!;

        Assert.Equal(189, s.HealthPercent);
        Assert.Null(s.SupplyCents);
        Assert.Null(s.Positions);
    }
}
