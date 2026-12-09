using System.Globalization;
using System.Text.Json;

namespace DigiByte.Wallet.Services.DigiDollarMint;

/// <summary>
/// The network's DigiDollar price feed as the node sees it (<c>GET /api/digidollar/stats</c>, Core's <c>getdigidollarstats</c>):
/// the oracle price, whether the next block has a signed price (a mint can only be priced when it has), the mint volatility
/// check and the system health. Shown so a person can see why a mint is priced as it is, or why it is waiting.
/// </summary>
public sealed record DdOracleStatus(
    /// <summary>The oracle price in millionths of a dollar per DGB (2417 = $0.002417).</summary>
    long PriceMicroUsd,
    /// <summary>The next block has a valid signed oracle price: mints can be priced.</summary>
    bool NextBlockReady,
    /// <summary>Core's reason when the next block has no usable price ("" or null when it has).</summary>
    string? DataError,
    /// <summary>The block the next price is for.</summary>
    int? CandidateHeight,
    /// <summary>How far the price is from its recent reference, in percent (0.62 = 0.62%).</summary>
    decimal? VolatilityPercent,
    /// <summary>The volatility at which minting is paused, in percent.</summary>
    decimal? VolatilityLimitPercent,
    /// <summary>Collateral against DigiDollar in circulation, in percent (191 = 191%).</summary>
    int? HealthPercent,
    /// <summary>Minting is restricted by the network (volatility or health), with Core's reason.</summary>
    bool MintingRestricted,
    string? RestrictedReason,
    /// <summary>
    /// True when <see cref="PriceMicroUsd"/> is the next block's signed price; false when the next block has none yet and it is
    /// the last price the node displayed (Core reports 0 for the next block while it waits).
    /// </summary>
    bool PriceForNextBlock = true)
{
    public decimal PriceUsd => PriceMicroUsd / 1_000_000m;

    /// <summary>Reads the stats JSON. Null when it has no price or no next-block readiness: never a guessed status.</summary>
    public static DdOracleStatus? Parse(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return null;
            var next = root.TryGetProperty("next_block_health", out var n) && n.ValueKind == JsonValueKind.Object ? n : (JsonElement?)null;
            var vol = root.TryGetProperty("mint_volatility", out var v) && v.ValueKind == JsonValueKind.Object ? v : (JsonElement?)null;

            var ready = Bool(next, "ready");
            // While the next block has no signed price Core reports 0 for it (and -1 for its health): fall back to the last
            // price and the current health, and say which it is, rather than show $0 or -1%.
            var nextPrice = Positive(Long(next, "oracle_price_micro_usd"));
            var price = nextPrice ?? Positive(Long(root, "oracle_price_micro_usd"));
            if (price is null || ready is null) return null;
            var health = NonNegative(Long(next, "health_percentage")) ?? NonNegative(Long(root, "health_percentage"));
            // Volatility is measured against the next block's price: without one there is no figure to show.
            var hasCandidate = Long(vol, "candidate_price_micro_usd") is null or > 0;

            var reason = Str(root, "minting_restricted_reason");
            var restricted = Bool(next, "minting_restricted") == true || Bool(vol, "minting_restricted") == true
                             || reason is { Length: > 0 } r && r != "none";
            var dataError = Str(next, "data_error") is { Length: > 0 } e ? e : Str(vol, "data_error") is { Length: > 0 } e2 ? e2 : null;
            return new DdOracleStatus(
                price.Value, ready.Value, dataError,
                (int?)Long(next, "candidate_height"),
                hasCandidate ? Dec(vol, "current_volatility") : null, Dec(vol, "protection_threshold"),
                (int?)health,
                restricted, reason is "none" ? null : reason,
                PriceForNextBlock: nextPrice is not null);
        }
        catch (JsonException) { return null; }
    }

    private static long? Positive(long? x) => x > 0 ? x : null;

    private static long? NonNegative(long? x) => x >= 0 ? x : null;

    private static JsonElement? Prop(JsonElement? o, string name) =>
        o is { } e && e.TryGetProperty(name, out var p) && p.ValueKind != JsonValueKind.Null ? p : null;

    private static long? Long(JsonElement? o, string name) =>
        Prop(o, name) is { ValueKind: JsonValueKind.Number } p && p.TryGetInt64(out var x) ? x : null;

    private static decimal? Dec(JsonElement? o, string name) =>
        Prop(o, name) is { ValueKind: JsonValueKind.Number } p && p.TryGetDecimal(out var x) ? x : null;

    private static bool? Bool(JsonElement? o, string name) =>
        Prop(o, name) is { } p && p.ValueKind is JsonValueKind.True or JsonValueKind.False ? p.GetBoolean() : null;

    private static string? Str(JsonElement? o, string name) =>
        Prop(o, name) is { ValueKind: JsonValueKind.String } p ? p.GetString() : null;
}
