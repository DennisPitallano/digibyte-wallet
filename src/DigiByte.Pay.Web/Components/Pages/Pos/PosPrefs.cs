using System.Text.Json.Serialization;

namespace DigiByte.Pay.Web.Components.Pages;

/// <summary>
/// Per-tablet display settings for the till (pos-store.js keeps them in localStorage). Applied as data attributes on
/// the POS root, so the layouts live in digipay-pos.css rather than in duplicated markup.
/// </summary>
public sealed class PosPrefs
{
    public const int MaxItems = 12;
    public const int MaxItemName = 24;
    public static readonly int[] DefaultTips = [10, 15, 20];

    public static readonly string[] Layouts = ["auto", "split", "stacked", "compact"];
    public static readonly string[] KeypadOrders = ["phone", "calculator"];
    public static readonly string[] Sides = ["right", "left"];
    public static readonly string[] WaitingDisplays = ["standard", "fullscreen"];

    /// <summary>auto (split on a wide landscape screen, stacked otherwise), split, stacked or compact.</summary>
    [JsonPropertyName("layout")] public string Layout { get; set; } = "auto";

    /// <summary>phone (1-2-3 on top) or calculator (7-8-9 on top).</summary>
    [JsonPropertyName("keypad")] public string Keypad { get; set; } = "phone";

    /// <summary>Which side the keypad sits on in the split layout.</summary>
    [JsonPropertyName("side")] public string Side { get; set; } = "right";

    /// <summary>standard, or fullscreen: amount and QR fill the screen while the customer pays.</summary>
    [JsonPropertyName("waiting")] public string Waiting { get; set; } = "standard";

    /// <summary>A short vibration on each key press, where the device supports it.</summary>
    [JsonPropertyName("haptics")] public bool Haptics { get; set; }

    /// <summary>A "00" key for currencies with two decimals (and in place of "." for currencies with none).</summary>
    [JsonPropertyName("doubleZero")] public bool DoubleZero { get; set; }

    /// <summary>Preset amounts per currency code, at most six each.</summary>
    [JsonPropertyName("quickAmounts")] public Dictionary<string, List<decimal>> QuickAmounts { get; set; } = new();

    /// <summary>Things the shop sells often, per currency code, at most <see cref="MaxItems"/> each.</summary>
    [JsonPropertyName("items")] public Dictionary<string, List<PosItem>> Items { get; set; } = new();

    /// <summary>Keep the screen from going to sleep while the till is open.</summary>
    [JsonPropertyName("stayAwake")] public bool StayAwake { get; set; } = true;

    /// <summary>The tip buttons in percent, lowest first; none means that the till doesn't ask.</summary>
    [JsonPropertyName("tips")] public List<int> Tips { get; set; } = [.. DefaultTips];

    /// <summary>A copy with every value checked: unknown choices fall back to the defaults, bad amounts are dropped.</summary>
    public static PosPrefs Normalize(PosPrefs? p)
    {
        var n = new PosPrefs();
        if (p is null) return n;
        n.Layout = Pick(p.Layout, Layouts);
        n.Keypad = Pick(p.Keypad, KeypadOrders);
        n.Side = Pick(p.Side, Sides);
        n.Waiting = Pick(p.Waiting, WaitingDisplays);
        n.Haptics = p.Haptics;
        n.DoubleZero = p.DoubleZero;
        foreach (var (code, amounts) in p.QuickAmounts ?? new())
        {
            if (PosEntry.NormalizeCurrency(code) is not { } c || amounts is null) continue;
            var clean = amounts.Select(a => PosEntry.Round(a, c)).Where(a => a > 0).Distinct().Take(6).ToList();
            if (clean.Count > 0) n.QuickAmounts[c] = clean;
        }
        foreach (var (code, items) in p.Items ?? new())
        {
            if (PosEntry.NormalizeCurrency(code) is not { } c || items is null) continue;
            var clean = items.Where(i => !string.IsNullOrWhiteSpace(i?.Name)).Select(i => new PosItem(Cut(i.Name.Trim()), PosEntry.Round(i.Price, c)))
                .Where(i => i.Price > 0).DistinctBy(i => i.Name, StringComparer.OrdinalIgnoreCase).Take(MaxItems).ToList();
            if (clean.Count > 0) n.Items[c] = clean;
        }
        n.StayAwake = p.StayAwake;
        n.Tips = CleanTips(p.Tips ?? [.. DefaultTips]);
        return n;
    }

    public IReadOnlyList<decimal> QuickAmountsFor(string code) =>
        QuickAmounts.TryGetValue(code, out var list) ? list : [];

    public IReadOnlyList<PosItem> ItemsFor(string code) =>
        Items.TryGetValue(code, out var list) ? list : [];

    /// <summary>Tips typed in settings ("5, 10 12%"). Nothing usable gives the usual ones: turning tips off has its own switch.</summary>
    public static List<int> ParseTips(string? text)
    {
        var typed = (text ?? "").Split([',', ';', ' ', '%'], StringSplitOptions.RemoveEmptyEntries)
            .Select(t => int.TryParse(t, out var v) ? v : 0).ToList();
        return CleanTips(typed) is { Count: > 0 } tips ? tips : [.. DefaultTips];
    }

    private static List<int> CleanTips(IEnumerable<int> tips) => tips.Where(t => t is > 0 and <= 100).Distinct().Take(4).Order().ToList();

    private static string Cut(string name) => name.Length > MaxItemName ? name[..MaxItemName] : name;

    private static string Pick(string? value, string[] allowed) =>
        allowed.FirstOrDefault(a => string.Equals(a, value?.Trim(), StringComparison.OrdinalIgnoreCase)) ?? allowed[0];
}

/// <summary>Something the shop sells often, with its price in the currency it is saved under.</summary>
public sealed record PosItem([property: JsonPropertyName("name")] string Name, [property: JsonPropertyName("price")] decimal Price);
