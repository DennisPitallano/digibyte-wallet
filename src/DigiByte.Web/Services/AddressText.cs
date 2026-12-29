namespace DigiByte.Web.Services;

/// <summary>How an address is written where a person has to compare it.</summary>
public static class AddressText
{
    /// <summary>The address in groups of four, so it can be compared group by group.</summary>
    public static string Chunk(string? address)
    {
        var a = address?.Trim() ?? "";
        return string.Join(" ", a.Chunk(4).Select(c => new string(c)));
    }

    /// <summary>
    /// A name that came with a link, made safe to show: no control or direction-changing characters, 64 at most. Null when
    /// nothing readable is left. It says who the link claims to pay, never who the address belongs to.
    /// </summary>
    public static string? ClaimedName(string? name)
    {
        if (name is null || name.Length > 64) return null;
        var clean = string.Concat(name.Where(c => char.GetUnicodeCategory(c) is not (System.Globalization.UnicodeCategory.Control
            or System.Globalization.UnicodeCategory.Format or System.Globalization.UnicodeCategory.LineSeparator
            or System.Globalization.UnicodeCategory.ParagraphSeparator or System.Globalization.UnicodeCategory.PrivateUse))).Trim();
        return clean.Length > 0 ? clean : null;
    }
}
