using System.Globalization;

namespace DigiByte.Web.Services;

/// <summary>
/// The text in the guide demonstration's amount field (spec 042 FR-011), written and read in the wallet's language. When the
/// language changes the field is rewritten with <see cref="Format"/>, so "2500.5" typed in English isn't read as 25,005 in Spanish.
/// </summary>
public static class GuideAmountText
{
    /// <summary>Dollars with up to two decimals and no grouping, as someone would type them: "2500,5" in Spanish.</summary>
    public static string Format(long cents, CultureInfo culture) => (cents / 100m).ToString("0.##", culture);

    /// <summary>The cents in typed text; 0 for anything that isn't a non-negative number. Grouping separators are ignored.</summary>
    public static long Read(string text, CultureInfo culture)
    {
        var cleaned = text.Replace(culture.NumberFormat.NumberGroupSeparator, "").Trim();
        return decimal.TryParse(cleaned, NumberStyles.Number, culture, out var dollars) && dollars >= 0
            ? (long)Math.Round(Math.Min(dollars, 1_000_000_000m) * 100m)
            : 0;
    }
}
