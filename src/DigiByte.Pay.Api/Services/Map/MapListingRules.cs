using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using DigiByte.Pay.Api.Data;

namespace DigiByte.Pay.Api.Services.Map;

/// <summary>What a merchant sends to save a listing (specs/048 contracts/api.md).</summary>
/// <param name="Hours">Per weekday (<c>mon</c> to <c>sun</c>) up to two spans such as <c>09:00-12:30</c>.</param>
public sealed record MapListingInput(
    string? Name, string? Category, string? Description, string? Website, string? Phone,
    Dictionary<string, string[]?>? Hours, string? TimeZone, string? Country,
    string? Address, double? Lat, double? Lon, bool Approximate, bool ShowRecentlyPaid, bool Publish);

/// <summary>
/// Checks and tidies listing fields (specs/048 data-model). Text stays exactly what was typed, HTML included: pages show it as
/// text, never as markup.
/// </summary>
public static partial class MapListingRules
{
    public const int MaxName = 60, MaxDescription = 280, MaxWebsite = 200, MaxPhone = 30, MaxAddress = 200, MaxReason = 280;
    public static readonly IReadOnlyList<string> Days = ["mon", "tue", "wed", "thu", "fri", "sat", "sun"];

    /// <summary>The tidied input, or the name of the first field that can't be accepted.</summary>
    /// <param name="complete">True when the listing is or will be public, so everything a card needs must be there.</param>
    public static (MapListingInput? Clean, string? Field) Check(MapListingInput input, IReadOnlySet<string> timeZones, bool complete)
    {
        var name = CleanText(input.Name);
        if (name is not { Length: >= 2 and <= MaxName }) return (null, "name");
        if (input.Category is null || !MapCategory.All.Contains(input.Category)) return (null, "category");
        var description = CleanText(input.Description);
        if (description?.Length > MaxDescription) return (null, "description");
        if (!TryWebsite(input.Website, MaxWebsite, out var website)) return (null, "website");
        var phone = CleanText(input.Phone);
        if (phone is not null && (phone.Length > MaxPhone || !Phone().IsMatch(phone))) return (null, "phone");

        if (!TryHours(input.Hours, out var hours)) return (null, "hours");
        var zone = CleanText(input.TimeZone);
        if (zone is null ? hours is not null : !timeZones.Contains(zone)) return (null, "timeZone");

        var country = CleanText(input.Country)?.ToUpperInvariant();
        if (country is null ? complete : !CountryCode().IsMatch(country)) return (null, "country");
        var address = CleanText(input.Address);
        if (address?.Length > MaxAddress || (complete && !input.Approximate && address is null)) return (null, "address");
        if (!IsPoint(input.Lat, input.Lon) || (complete && input.Lat is null)) return (null, "location");

        return (new(name, input.Category, description, website, phone, hours, zone, country ?? "", address,
            Round(input.Lat), Round(input.Lon), input.Approximate, input.ShowRecentlyPaid, input.Publish), null);
    }

    /// <summary>Both or neither, and on the globe.</summary>
    public static bool IsPoint(double? lat, double? lon) =>
        (lat is null && lon is null) || (lat is >= -90 and <= 90 && lon is >= -180 and <= 180);

    /// <summary>An operator's reason or a visitor's note, or null when there isn't a usable one.</summary>
    public static string? Reason(string? text) => CleanText(text) is { Length: <= MaxReason } reason ? reason : null;

    // Five decimals are about a metre.
    private static double? Round(double? degrees) => degrees is { } d ? Math.Round(d, 5) : null;

    /// <summary>One line, without control characters or the marks that reverse the reading direction of what follows.</summary>
    private static string? CleanText(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var result = new StringBuilder(text.Length);
        foreach (var c in text)
        {
            if (c is >= '\u202A' and <= '\u202E' or >= '\u2066' and <= '\u2069') continue;
            if (char.IsControl(c) || char.IsWhiteSpace(c))
            {
                if (result.Length > 0 && result[^1] != ' ') result.Append(' ');
            }
            else result.Append(c);
        }
        var clean = result.ToString().Trim();
        return clean.Length == 0 ? null : clean;
    }

    /// <summary>An ordinary secure web address, or nothing. No sign-in details in it: they can hide the real host.</summary>
    public static bool TryWebsite(string? text, int max, out string? website)
    {
        website = null;
        if (string.IsNullOrWhiteSpace(text)) return true;
        if (!Uri.TryCreate(text.Trim(), UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps
            || uri.UserInfo.Length > 0 || uri.HostNameType != UriHostNameType.Dns || !uri.Host.Contains('.')
            || uri.AbsoluteUri.Length > max) return false;
        website = uri.AbsoluteUri;
        return true;
    }

    private static bool TryHours(Dictionary<string, string[]?>? input, out Dictionary<string, string[]?>? hours)
    {
        hours = null;
        if (input is null) return true;
        if (input.Keys.Any(k => !Days.Contains(k))) return false;
        var clean = new Dictionary<string, string[]?>();
        foreach (var day in Days)
        {
            if (input.GetValueOrDefault(day) is not { Length: > 0 } spans) continue;
            if (spans.Length > 2) return false;
            var previousEnd = TimeSpan.MinValue;
            foreach (var span in spans)
            {
                if (span is null || Span().Match(span) is not { Success: true } match) return false;
                var start = TimeSpan.ParseExact(match.Groups[1].Value, "hh\\:mm", CultureInfo.InvariantCulture);
                var end = TimeSpan.ParseExact(match.Groups[2].Value, "hh\\:mm", CultureInfo.InvariantCulture);
                if (start < previousEnd) return false;
                // Ending at or before the start means past midnight, so nothing can follow it that day.
                previousEnd = end <= start ? TimeSpan.MaxValue : end;
            }
            clean[day] = spans;
        }
        if (clean.Count > 0) hours = clean;
        return true;
    }

    public static string? SerializeHours(Dictionary<string, string[]?>? hours) => hours is null ? null : JsonSerializer.Serialize(hours);

    public static Dictionary<string, string[]?>? ParseHours(string? json) =>
        json is null ? null : JsonSerializer.Deserialize<Dictionary<string, string[]?>>(json);

    [GeneratedRegex(@"^(?=.*[0-9])[0-9 +()\-]+\z")]
    private static partial Regex Phone();

    [GeneratedRegex(@"^[A-Z]{2}\z")]
    private static partial Regex CountryCode();

    [GeneratedRegex(@"^((?:[01][0-9]|2[0-3]):[0-5][0-9])-((?:[01][0-9]|2[0-3]):[0-5][0-9])\z")]
    private static partial Regex Span();
}
