using System.Text.Json;
using System.Text.RegularExpressions;

namespace DigiByte.Pay.Web.Components.Shared;

/// <summary>
/// The merchant's choices for a storefront sign (specs/045). Kept in the browser, per store; anything unknown or
/// damaged falls back to the default, so a sign can always be drawn.
/// </summary>
public sealed partial record StorefrontDesign
{
    public const string DefaultAccent = "#0066cc";
    public const string DefaultHeadline = "Pay with DigiByte";
    public const int MaxHeadline = 40;
    public const int MaxMessage = 90;

    public static readonly IReadOnlyList<(string Value, string Label)> Formats =
        [("poster", "Poster"), ("card", "Counter card"), ("tent", "Table tent"), ("stickers", "Stickers")];

    public static readonly IReadOnlyList<(string Value, string Label)> Styles =
        [("classic", "Classic"), ("bold", "Bold"), ("ink-saver", "Ink saver")];

    public static readonly IReadOnlyList<(string Value, string Label)> QrLogos =
        [("digibyte", "DigiByte"), ("mine", "My logo"), ("none", "None")];

    public static readonly IReadOnlyList<(string Value, string Label)> Borders =
        [("none", "None"), ("line", "Line"), ("rounded", "Rounded"), ("double", "Double"), ("corners", "Corners")];

    public string Format { get; init; } = "poster";
    public string Style { get; init; } = "classic";
    public string Accent { get; init; } = DefaultAccent;
    public string Headline { get; init; } = DefaultHeadline;
    public string Message { get; init; } = "";
    public string Paper { get; init; } = "a4";
    /// <summary>A PNG, JPEG or WebP data URL, or null.</summary>
    public string? Logo { get; init; }
    /// <summary>What sits in the middle of the QR code; "mine" draws <see cref="Logo"/>.</summary>
    public string QrLogo { get; init; } = "digibyte";
    public string Border { get; init; } = "none";

    public static StorefrontDesign Default(string? storeCurrency) =>
        new() { Paper = string.Equals(storeCurrency, "USD", StringComparison.OrdinalIgnoreCase) ? "letter" : "a4" };

    /// <summary>This design with every value it can't use replaced by the default.</summary>
    public StorefrontDesign Normalised(string? storeCurrency)
    {
        var fallback = Default(storeCurrency);
        return new StorefrontDesign
        {
            Format = Formats.Any(f => f.Value == Format) ? Format : fallback.Format,
            Style = Styles.Any(s => s.Value == Style) ? Style : fallback.Style,
            Accent = Accent is not null && AccentPattern().IsMatch(Accent) ? Accent : fallback.Accent,
            Headline = Headline is { Length: <= MaxHeadline } && !string.IsNullOrWhiteSpace(Headline) ? Headline : fallback.Headline,
            Message = Message is { Length: <= MaxMessage } ? Message : "",
            Paper = Paper is "a4" or "letter" ? Paper : fallback.Paper,
            Logo = Logo is not null && LogoPattern().IsMatch(Logo) ? Logo : null,
            QrLogo = QrLogos.Any(q => q.Value == QrLogo) ? QrLogo : fallback.QrLogo,
            Border = Borders.Any(b => b.Value == Border) ? Border : fallback.Border,
        };
    }

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public string Serialize() => JsonSerializer.Serialize(this, Json);

    public static StorefrontDesign Parse(string? stored, string? storeCurrency)
    {
        if (string.IsNullOrWhiteSpace(stored)) return Default(storeCurrency);
        try { return JsonSerializer.Deserialize<StorefrontDesign>(stored, Json)?.Normalised(storeCurrency) ?? Default(storeCurrency); }
        catch (JsonException) { return Default(storeCurrency); }
    }

    [GeneratedRegex(@"^#[0-9a-fA-F]{6}\z")]
    private static partial Regex AccentPattern();

    [GeneratedRegex(@"^data:image/(png|jpeg|webp);base64,[A-Za-z0-9+/]+={0,2}\z")]
    private static partial Regex LogoPattern();
}
