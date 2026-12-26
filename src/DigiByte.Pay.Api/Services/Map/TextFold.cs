using System.Globalization;
using System.Text;

namespace DigiByte.Pay.Api.Services.Map;

/// <summary>Reduces a name to what matters when comparing: no case, accents or punctuation, single spaces.</summary>
public static class TextFold
{
    public static string Fold(string text)
    {
        var result = new StringBuilder(text.Length);
        foreach (var c in text.Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark || c is '\'' or '’' or '‘' or 'ʼ' or '`' or '.') continue;
            var lower = char.ToLowerInvariant(c);
            // Letters that are not a plain letter plus an accent.
            var plain = lower switch { 'ß' => "ss", 'ø' => "o", 'ł' => "l", 'đ' or 'ð' => "d", 'æ' => "ae", 'œ' => "oe", 'ı' => "i", 'þ' => "th", _ => null };
            if (plain is not null) result.Append(plain);
            else if (char.IsLetterOrDigit(lower) || char.IsSurrogate(lower) || char.GetUnicodeCategory(lower) == UnicodeCategory.SpacingCombiningMark) result.Append(lower);
            else if (result.Length > 0 && result[^1] != ' ') result.Append(' ');
        }
        return result.ToString().TrimEnd();
    }
}
