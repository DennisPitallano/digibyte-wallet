using System.Text.Json;

namespace DigiByte.NodeApi.DigiDollar;

/// <summary>
/// Maps node RPC output to the wallet-facing fields of <c>GET /api/digidollar/health</c>
/// (contracts/nodeapi-digidollar-read.md): oracle price/height, protection flags, node/network height, index lag.
///
/// The exact RPC field names for the protection status are not documented in the source we could read, so the
/// mapper accepts the likely spellings; verify against a live node (quickstart step 4, scenario 12) before shipping.
/// </summary>
public static class DdHealthMapper
{
    /// <summary>Blocks are 15 seconds apart on DigiByte, used to turn the oracle price age into a height.</summary>
    public const int BlockSeconds = 15;

    public sealed record OracleInfo(long PriceMicroUsd, int Height);

    public sealed record ProtectionInfo(bool ErrActive, bool VolatilityFreeze, decimal? SystemCollateralPercent);

    /// <summary>
    /// How old the oracle price is, in seconds, and whether the node itself calls it stale.
    /// DigiByte Core's <c>getoracleprice</c> gives <c>last_update_time</c> (unix seconds) and <c>is_stale</c>;
    /// an <c>age_seconds</c> field, if a node ever sends one, is used as is. Either part is null when the node
    /// does not say. A time in the future counts as age 0.
    /// </summary>
    public static (long? AgeSeconds, bool? NodeSaysStale) ReadOracleAge(JsonElement oracle, long nowUnixSeconds)
    {
        if (oracle.ValueKind != JsonValueKind.Object) return (null, null);

        long? age = null;
        if (oracle.TryGetProperty("age_seconds", out var a) && a.ValueKind == JsonValueKind.Number
            && a.TryGetInt64(out var seconds) && seconds >= 0)
            age = seconds;
        else if (oracle.TryGetProperty("last_update_time", out var t) && t.ValueKind == JsonValueKind.Number
                 && t.TryGetInt64(out var updated) && updated > 0)
            age = Math.Max(0, nowUnixSeconds - updated);

        bool? nodeStale = oracle.TryGetProperty("is_stale", out var s) && s.ValueKind is JsonValueKind.True or JsonValueKind.False
            ? s.GetBoolean()
            : null;
        return (age, nodeStale);
    }

    /// <summary>The oracle, or null when there is no usable (positive) price.</summary>
    public static OracleInfo? MapOracle(decimal priceUsd, long ageSeconds, int nodeHeight)
    {
        if (priceUsd <= 0) return null;
        var ageBlocks = ageSeconds <= 0 ? 0 : (int)(ageSeconds / BlockSeconds);
        return new OracleInfo((long)Math.Round(priceUsd * 1_000_000m), Math.Max(0, nodeHeight - ageBlocks));
    }

    public static ProtectionInfo MapProtection(JsonElement? status, decimal systemHealthPercent)
    {
        var err = false;
        var freeze = false;
        if (status is { ValueKind: JsonValueKind.Object } s)
        {
            err = ReadBool(s, "err_active", "errActive", "err", "emergency_redemption_ratio_active");
            freeze = ReadBool(s, "volatility_freeze", "volatilityFreeze", "volatility_freeze_active", "freeze_active");
        }
        return new ProtectionInfo(err, freeze, systemHealthPercent > 0 ? systemHealthPercent : null);
    }

    private static bool ReadBool(JsonElement obj, params string[] names)
    {
        foreach (var n in names)
            if (obj.TryGetProperty(n, out var v))
                return v.ValueKind switch
                {
                    JsonValueKind.True => true,
                    JsonValueKind.False => false,
                    JsonValueKind.String => bool.TryParse(v.GetString(), out var b) && b,
                    _ => false,
                };
        return false;
    }
}
