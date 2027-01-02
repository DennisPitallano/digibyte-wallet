using System.Text.Json;
using DigiByte.Wallet.Models;

namespace DigiByte.Pay.Api.Services;

public sealed record PosItem(string Name, decimal Price);

/// <summary>The things a store sells often, by currency code. Every till of the store shows them as buttons.</summary>
public static class PosItems
{
    public const int MaxPerCurrency = 12;
    public const int MaxName = 24;
    public const int MaxCurrencies = 10;
    public const decimal MaxPrice = 1_000_000_000m;

    public static Dictionary<string, List<PosItem>> Read(string? json)
    {
        if (string.IsNullOrEmpty(json)) return [];
        try { return JsonSerializer.Deserialize<Dictionary<string, List<PosItem>>>(json, JsonSerializerOptions.Web) ?? []; }
        catch (JsonException) { return []; }
    }

    /// <summary>Checks a whole new list and returns what to store; null when it is empty.</summary>
    public static bool TryWrite(Dictionary<string, List<PosItem>> items, out string? json, out string? error)
    {
        json = error = null;
        var clean = new SortedDictionary<string, List<PosItem>>(StringComparer.Ordinal);
        foreach (var (key, list) in items)
        {
            var code = key.Trim().ToUpperInvariant();
            if (code is not ("DGB" or "DD") && FiatCurrencies.Find(code) is null) { error = $"posItems: {(key.Length > 8 ? "unknown" : key)} is not a supported currency"; return false; }
            if (list is not { Count: > 0 }) continue;
            if (list.Count > MaxPerCurrency) { error = $"posItems: at most {MaxPerCurrency} items per currency"; return false; }
            var decimals = code == "DGB" ? 8 : code == "DD" ? 2 : FiatCurrencies.DecimalsFor(code);
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var kept = new List<PosItem>();
            foreach (var item in list)
            {
                var name = item?.Name?.Trim() ?? "";
                if (name.Length is 0 or > MaxName || name.Any(char.IsControl)) { error = $"posItems: a name must be 1-{MaxName} characters"; return false; }
                if (!names.Add(name)) { error = $"posItems: {name} is there twice"; return false; }
                var price = item!.Price is > 0 and <= MaxPrice ? Math.Round(item.Price, decimals, MidpointRounding.AwayFromZero) : 0m;
                if (price <= 0) { error = $"posItems: {name} needs a price above zero"; return false; }
                kept.Add(new PosItem(name, price));
            }
            if (!clean.TryAdd(code, kept)) { error = $"posItems: {code} is there twice"; return false; }
        }
        if (clean.Count > MaxCurrencies) { error = $"posItems: at most {MaxCurrencies} currencies"; return false; }
        if (clean.Count > 0) json = JsonSerializer.Serialize(clean, JsonSerializerOptions.Web);
        return true;
    }
}
