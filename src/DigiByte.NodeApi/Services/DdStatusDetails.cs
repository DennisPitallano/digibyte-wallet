using System.Globalization;
using System.Text.Json;

namespace DigiByte.NodeApi.Services;

/// <summary>DigiDollar system totals, from <c>getdigidollarstats</c>.</summary>
public sealed record DdSystem(
    int? HealthPercent,
    string? HealthStatus,
    long? SupplyCents,
    decimal? CollateralDgb,
    int? Positions);

/// <summary>DigiDollar protections, from <c>getprotectionstatus</c>.</summary>
public sealed record DdProtection(
    string? Overall,
    decimal? DcaMultiplier,
    string? DcaTier,
    bool? ErrActive,
    decimal? VolatilityPercent,
    decimal? VolatilityLimitPercent,
    bool? MintingRestricted,
    string? RestrictedReason);

/// <summary>One price oracle, from <c>getoracles</c>. Price and update age are null when it has sent none.</summary>
public sealed record DdOracle(
    int Id,
    string Name,
    string? Status,
    decimal? PriceUsd,
    long? UpdatedAgeSeconds,
    string? Heartbeat,
    long? HeartbeatAgeSeconds,
    string? Version);

/// <summary>The oracle set: how many report a price now, how many are online, how many must agree.</summary>
public sealed record DdOracles(
    int Total,
    int? Required,
    int Reporting,
    int Online,
    int? PriceHeight,
    int? ValidityBlocks,
    IReadOnlyList<DdOracle> List);

/// <summary>
/// Reads the DigiDollar detail RPCs into the status snapshot (specs/038). Every field is optional: a node that
/// leaves one out, or sends it in another type, gives null for that field rather than failing the whole part.
/// Oracle endpoints and public keys are left out on purpose: the page shows who reports, not where they live.
/// </summary>
public static class DdStatusDetails
{
    public static DdSystem? ReadSystem(JsonElement stats)
    {
        if (stats.ValueKind != JsonValueKind.Object) return null;
        decimal? supply = Dec(stats, "total_dd_supply");
        return new DdSystem(
            HealthPercent: Int(stats, "health_percentage") ?? Int(stats, "system_collateral_ratio"),
            HealthStatus: Str(stats, "health_status"),
            SupplyCents: supply is { } s ? (long)Math.Round(s) : null,
            CollateralDgb: Dec(stats, "total_collateral_dgb") ?? Dec(stats, "total_collateral_locked"),
            Positions: Int(stats, "active_positions"));
    }

    public static DdProtection? ReadProtection(JsonElement status)
    {
        if (status.ValueKind != JsonValueKind.Object) return null;
        var overall = Obj(status, "overall");
        var dca = Obj(status, "dca");
        var err = Obj(status, "err");
        var vol = Obj(status, "volatility");
        var oracle = Obj(status, "oracle");

        bool? restricted = Bool(oracle, "minting_restricted") is true || Bool(vol, "minting_restricted") is true
            ? true
            : Bool(oracle, "minting_restricted") ?? Bool(vol, "minting_restricted");
        var reason = Str(oracle, "minting_restricted_reason") ?? Str(vol, "rejection_reason");
        if (reason == "none") reason = null;

        return new DdProtection(
            Overall: Str(overall, "status"),
            DcaMultiplier: Dec(dca, "current_multiplier"),
            DcaTier: Str(dca, "tier"),
            ErrActive: Bool(err, "active"),
            VolatilityPercent: Dec(vol, "current_volatility"),
            VolatilityLimitPercent: Dec(vol, "protection_threshold"),
            MintingRestricted: restricted,
            RestrictedReason: reason);
    }

    /// <param name="oracles">The <c>getoracles</c> array.</param>
    /// <param name="price">The <c>getoracleprice</c> object, for the height the price is from; may be undefined.</param>
    /// <param name="deployment">The <c>getdigidollardeploymentinfo</c> object, for the required count; may be undefined.</param>
    public static DdOracles? ReadOracles(JsonElement oracles, JsonElement price, JsonElement deployment, long nowUnixSeconds)
    {
        if (oracles.ValueKind != JsonValueKind.Array) return null;

        var list = new List<DdOracle>();
        int? required = Int(deployment, "oracle_consensus_required");
        int? total = Int(deployment, "oracle_total_slots");
        foreach (var o in oracles.EnumerateArray())
        {
            if (o.ValueKind != JsonValueKind.Object || Int(o, "oracle_id") is not { } id) continue;
            required ??= Int(o, "consensus_threshold");
            total ??= Int(o, "total_oracle_slots");

            var priceUsd = Dec(o, "last_price_usd");
            var updated = Long(o, "last_update");
            list.Add(new DdOracle(
                Id: id,
                Name: Str(o, "name") ?? $"Oracle {id}",
                Status: Str(o, "status"),
                PriceUsd: priceUsd is > 0 ? priceUsd : null,
                UpdatedAgeSeconds: updated is > 0 ? Math.Max(0, nowUnixSeconds - updated.Value) : null,
                Heartbeat: Str(o, "heartbeat_status"),
                HeartbeatAgeSeconds: Long(o, "heartbeat_age_seconds") is >= 0 and var hb ? hb : null,
                Version: Str(o, "software_version")));
        }
        list.Sort((a, b) => a.Id.CompareTo(b.Id));

        return new DdOracles(
            Total: Math.Max(total ?? 0, list.Count),
            Required: required,
            Reporting: list.Count(o => o.Status == "reporting"),
            Online: list.Count(o => o.Heartbeat == "fresh"),
            PriceHeight: Int(price, "last_update_height"),
            ValidityBlocks: Int(price, "validity_blocks"),
            List: list);
    }

    private static JsonElement Obj(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Object ? v : default;

    private static string? Str(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String
            ? v.GetString() is { Length: > 0 } s ? s : null
            : null;

    private static bool? Bool(JsonElement e, string name) =>
        e.ValueKind == JsonValueKind.Object && e.TryGetProperty(name, out var v) && v.ValueKind is JsonValueKind.True or JsonValueKind.False
            ? v.GetBoolean()
            : null;

    private static decimal? Dec(JsonElement e, string name)
    {
        if (e.ValueKind != JsonValueKind.Object || !e.TryGetProperty(name, out var v)) return null;
        if (v.ValueKind == JsonValueKind.Number && v.TryGetDecimal(out var d)) return d;
        if (v.ValueKind == JsonValueKind.String && decimal.TryParse(v.GetString(), NumberStyles.Number, CultureInfo.InvariantCulture, out var p)) return p;
        return null;
    }

    private static long? Long(JsonElement e, string name) => Dec(e, name) is { } d && d == Math.Floor(d) && d is >= long.MinValue and <= long.MaxValue ? (long)d : null;

    private static int? Int(JsonElement e, string name) => Long(e, name) is { } l and >= int.MinValue and <= int.MaxValue ? (int)l : null;
}
