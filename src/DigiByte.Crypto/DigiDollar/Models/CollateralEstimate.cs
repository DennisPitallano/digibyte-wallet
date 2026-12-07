namespace DigiByte.Crypto.DigiDollar.Models;

/// <summary>The node's <c>estimatecollateral</c> answer, as parsed (data-model.md "CollateralEstimate").</summary>
public sealed record CollateralEstimate(
    long PrincipalCents,
    int Tier,
    long PriceMicroUsd,
    int Health,
    int FactorBps,
    int EffectiveRatio,
    long MinimumSats,
    long WalletSats,
    bool Restricted,
    string? Reason,
    int Height);

/// <summary>
/// The result of <see cref="CollateralCalculator.CheckQuote"/>: a <see cref="CollateralQuote"/> the wallet may build from,
/// or <see cref="NoQuote"/> with the reason.
/// </summary>
public abstract record CollateralQuoteResult
{
    private protected CollateralQuoteResult() { }
}

/// <summary>A checked quote. Usable for building until <see cref="UsableUntilHeight"/> (quote height + 4, FR-022b).</summary>
public sealed record CollateralQuote(
    long PrincipalCents,
    int Tier,
    long PriceMicroUsd,
    int Health,
    int FactorBps,
    int EffectiveRatio,
    long MinimumSats,
    long WalletSats,
    int Height) : CollateralQuoteResult
{
    /// <summary>How many blocks after its height a quote may still be built from.</summary>
    public const int MaxAgeBlocks = 4;

    public int UsableUntilHeight => Height + MaxAgeBlocks;
}

/// <summary>No usable quote: <c>restricted:&lt;reason&gt;</c>, <c>factor_band_mismatch</c>, <c>minimum_mismatch</c>,
/// <c>margin_mismatch</c>, <c>missing_field</c> or <c>unavailable</c>.</summary>
public sealed record NoQuote(string Reason) : CollateralQuoteResult;

/// <summary>
/// Turns the node API's <c>/api/digidollar/collateral/estimate</c> JSON (Core's <c>estimatecollateral</c> plus the node's
/// <c>height</c>) into a <see cref="CollateralEstimate"/> (spec 015 T051). A missing or wrong-typed field gives
/// <c>NoQuote("missing_field")</c>, never a default (US5 acceptance 4). DGB amounts are read as exact decimals.
/// </summary>
public static class CollateralEstimateParser
{
    public static bool TryParse(string json, out CollateralEstimate? estimate, out NoQuote? failure)
    {
        estimate = null;
        failure = new NoQuote("missing_field");
        System.Text.Json.JsonDocument doc;
        try { doc = System.Text.Json.JsonDocument.Parse(json); }
        catch (System.Text.Json.JsonException) { return false; }

        using (doc)
        {
            var root = doc.RootElement;
            if (root.ValueKind != System.Text.Json.JsonValueKind.Object) return false;
            if (!Long(root, "dd_amount", out var cents) || !Int(root, "lock_tier", out var tier)
                || !Long(root, "oracle_price_micro_usd", out var price) || !Int(root, "system_health", out var health)
                || !Decimal(root, "dca_multiplier", out var multiplier) || !Int(root, "effective_ratio", out var ratio)
                || !Sats(root, "minimum_required_dgb", out var minimum) || !Sats(root, "wallet_collateral_dgb", out var wallet)
                || !Bool(root, "minting_restricted", out var restricted) || !Int(root, "height", out var height))
                return false;
            string? reason = root.TryGetProperty("minting_restricted_reason", out var r) && r.ValueKind == System.Text.Json.JsonValueKind.String
                ? r.GetString() : null;
            var factor = multiplier * 10_000m;
            if (factor != decimal.Truncate(factor) || factor <= 0 || factor > int.MaxValue) return false;

            estimate = new CollateralEstimate(cents, tier, price, health, (int)factor, ratio, minimum, wallet, restricted, reason, height);
            failure = null;
            return true;
        }
    }

    /// <summary>Parses and checks in one step: <see cref="CollateralQuote"/> or <see cref="NoQuote"/>.</summary>
    public static CollateralQuoteResult ParseAndCheck(string json) =>
        TryParse(json, out var estimate, out var failure) ? CollateralCalculator.CheckQuote(estimate) : failure!;

    private static bool Long(System.Text.Json.JsonElement e, string name, out long value)
    {
        value = 0;
        return e.TryGetProperty(name, out var p) && p.ValueKind == System.Text.Json.JsonValueKind.Number && p.TryGetInt64(out value);
    }

    private static bool Int(System.Text.Json.JsonElement e, string name, out int value)
    {
        value = 0;
        return e.TryGetProperty(name, out var p) && p.ValueKind == System.Text.Json.JsonValueKind.Number && p.TryGetInt32(out value);
    }

    private static bool Decimal(System.Text.Json.JsonElement e, string name, out decimal value)
    {
        value = 0;
        return e.TryGetProperty(name, out var p) && p.ValueKind == System.Text.Json.JsonValueKind.Number && p.TryGetDecimal(out value);
    }

    private static bool Bool(System.Text.Json.JsonElement e, string name, out bool value)
    {
        value = false;
        if (!e.TryGetProperty(name, out var p) || p.ValueKind is not (System.Text.Json.JsonValueKind.True or System.Text.Json.JsonValueKind.False))
            return false;
        value = p.GetBoolean();
        return true;
    }

    /// <summary>A DGB amount (Core's <c>ValueFromAmount</c>, a number with up to 8 decimals) as whole sats.</summary>
    private static bool Sats(System.Text.Json.JsonElement e, string name, out long sats)
    {
        sats = 0;
        if (!Decimal(e, name, out var dgb)) return false;
        var s = dgb * 100_000_000m;
        if (s != decimal.Truncate(s) || s < 0 || s > long.MaxValue) return false;
        sats = (long)s;
        return true;
    }
}
