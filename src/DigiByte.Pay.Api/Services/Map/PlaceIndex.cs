using System.Globalization;
using System.IO.Compression;
using System.Text;

namespace DigiByte.Pay.Api.Services.Map;

/// <param name="Region">State or province. Empty for a country.</param>
/// <param name="Country">ISO 3166-1 alpha-2.</param>
/// <param name="TimeZone">IANA name. Null for a country.</param>
public sealed record FoundPlace(string Name, string Region, string Country, double Lat, double Lon, string? TimeZone)
{
    public bool IsCountry => TimeZone is null;
}

/// <summary>
/// Towns over 5,000 people and countries, searched in memory, so nobody outside DigiPay sees what a visitor types (specs/048
/// research R4). Built by scripts/map/build-places.mjs from GeoNames (CC BY 4.0). Loaded on first use and kept compact: all
/// spellings are one block of bytes, because memory is what this costs to host.
/// </summary>
public sealed class PlaceIndex
{
    public const int MinQuery = 2;
    public const int MaxQuery = 60;
    public const int MaxResults = 8;
    private const byte Separator = (byte)'\n';

    private readonly Lazy<Data> _data = new(Load);

    private sealed record Data(byte[] Text, int[] Starts, string[] Names, ushort[] Regions, ushort[] Countries, ushort[] Zones,
        float[] Lats, float[] Lons, string[] Shared, string[] SharedFolded, Dictionary<string, string> CountryNames);

    public static bool IsValidQuery(string? query) => query?.Trim().Length is >= MinQuery and <= MaxQuery;

    private IReadOnlySet<string>? _timeZones;

    public IReadOnlySet<string> TimeZones => _timeZones ??= ZonesWhere(_ => true);

    /// <summary>The time zones used by a country's towns.</summary>
    public IReadOnlySet<string> TimeZonesOf(string country) => ZonesWhere(row => _data.Value.Shared[_data.Value.Countries[row]] == country);

    private HashSet<string> ZonesWhere(Func<int, bool> wanted)
    {
        var data = _data.Value;
        var zones = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < data.Names.Length; i++)
            if (data.Shared[data.Zones[i]] is { Length: > 0 } zone && !zones.Contains(zone) && wanted(i)) zones.Add(zone);
        return zones;
    }

    /// <summary>Up to 8 places whose name starts with the text: full matches first, then larger ones. "Paris, Texas" narrows.</summary>
    public IReadOnlyList<FoundPlace> Search(string query)
    {
        if (!IsValidQuery(query)) return [];
        var parts = query.Split(',').Select(TextFold.Fold).Where(p => p.Length > 0).ToArray();
        if (parts.Length == 0 || parts[0].Length < MinQuery) return [];

        var data = _data.Value;
        var rows = new List<int>(MaxResults);
        Collect(data, Encoding.UTF8.GetBytes($"\n{parts[0]}\n"), parts.AsSpan(1), rows);
        Collect(data, Encoding.UTF8.GetBytes($"\n{parts[0]}"), parts.AsSpan(1), rows);
        return rows.ConvertAll(r => At(data, r));
    }

    /// <summary>The town closest to a point: a good guess for its country and time zone.</summary>
    public FoundPlace Nearest(double lat, double lon) => Nearest(lat, lon, null)!;

    /// <summary>The closest town of one country; null when the list has none there.</summary>
    public FoundPlace? Nearest(double lat, double lon, string? country)
    {
        var data = _data.Value;
        var widthOfDegree = Math.Cos(lat * Math.PI / 180);
        var (best, bestDistance) = (-1, double.MaxValue);
        for (var i = 0; i < data.Names.Length; i++)
        {
            if (data.Shared[data.Zones[i]].Length == 0 || (country is not null && data.Shared[data.Countries[i]] != country)) continue;
            var dLat = data.Lats[i] - lat;
            var dLon = Math.Abs(data.Lons[i] - lon);
            if (dLon > 180) dLon = 360 - dLon;
            dLon *= widthOfDegree;
            var distance = dLat * dLat + dLon * dLon;
            if (distance < bestDistance) (best, bestDistance) = (i, distance);
        }
        return best < 0 ? null : At(data, best);
    }

    /// <summary>The town a page got from <see cref="Search"/>; null when it isn't one of ours.</summary>
    public FoundPlace? FindTown(string name, string country, double lat, double lon)
    {
        var data = _data.Value;
        for (var i = 0; i < data.Names.Length; i++)
            if (Math.Abs(data.Lats[i] - lat) < 0.0002 && Math.Abs(data.Lons[i] - lon) < 0.0002 && data.Names[i] == name
                && data.Shared[data.Countries[i]] == country && data.Shared[data.Zones[i]].Length > 0) return At(data, i);
        return null;
    }

    // Rows are stored countries first, then by size, so the first matches are the ones to show.
    private static void Collect(Data data, ReadOnlySpan<byte> wanted, ReadOnlySpan<string> within, List<int> rows)
    {
        for (var from = 0; rows.Count < MaxResults && from < data.Text.Length;)
        {
            var hit = data.Text.AsSpan(from).IndexOf(wanted);
            if (hit < 0) return;
            var row = Array.BinarySearch(data.Starts, from + hit);
            if (row < 0) row = ~row - 1;
            if (!rows.Contains(row) && IsWithin(data, row, within)) rows.Add(row);
            from = row + 1 < data.Starts.Length ? data.Starts[row + 1] : data.Text.Length;
        }
    }

    private static bool IsWithin(Data data, int row, ReadOnlySpan<string> within)
    {
        var code = data.Shared[data.Countries[row]];
        foreach (var part in within)
        {
            if (string.Equals(code, part, StringComparison.OrdinalIgnoreCase)
                || data.SharedFolded[data.Regions[row]].StartsWith(part, StringComparison.Ordinal)
                || (part.Length > 2 && data.CountryNames.GetValueOrDefault(code, "").StartsWith(part, StringComparison.Ordinal))) continue;
            return false;
        }
        return true;
    }

    private static FoundPlace At(Data data, int row)
    {
        var zone = data.Shared[data.Zones[row]];
        return new(data.Names[row], data.Shared[data.Regions[row]], data.Shared[data.Countries[row]],
            Math.Round(data.Lats[row], 4), Math.Round(data.Lons[row], 4), zone.Length == 0 ? null : zone);
    }

    private static Data Load()
    {
        using var packed = typeof(PlaceIndex).Assembly.GetManifestResourceStream("DigiByte.Pay.Api.Resources.places.tsv.gz")
            ?? throw new InvalidOperationException("The place list is missing from this build.");
        using var reader = new StreamReader(new GZipStream(packed, CompressionMode.Decompress), Encoding.UTF8);

        var text = new MemoryStream();
        List<int> starts = [];
        List<string> names = [], shared = [];
        List<ushort> regions = [], countries = [], zones = [];
        List<float> lats = [], lons = [];
        var countryNames = new Dictionary<string, string>(StringComparer.Ordinal);
        var known = new Dictionary<string, ushort>(StringComparer.Ordinal);
        ushort Share(string value)
        {
            if (known.TryGetValue(value, out var index)) return index;
            shared.Add(value);
            return known[value] = checked((ushort)(shared.Count - 1));
        }

        var spellings = new HashSet<string>(StringComparer.Ordinal);
        while (reader.ReadLine() is { } line)
        {
            var c = line.Split('\t');
            starts.Add((int)text.Length);
            names.Add(c[0]);
            regions.Add(Share(c[2]));
            countries.Add(Share(c[3]));
            lats.Add(float.Parse(c[4], CultureInfo.InvariantCulture));
            lons.Add(float.Parse(c[5], CultureInfo.InvariantCulture));
            zones.Add(Share(c[6]));
            if (c[6].Length == 0) countryNames[c[3]] = TextFold.Fold(c[0]);

            spellings.Clear();
            spellings.Add(TextFold.Fold(c[0]));
            if (c[1].Length > 0)
                foreach (var other in c[1].Split('|')) spellings.Add(TextFold.Fold(other));
            foreach (var s in spellings)
            {
                if (s.Length == 0) continue;
                text.WriteByte(Separator);
                text.Write(Encoding.UTF8.GetBytes(s));
            }
            text.WriteByte(Separator);
        }
        return new(text.ToArray(), [.. starts], [.. names], [.. regions], [.. countries], [.. zones], [.. lats], [.. lons],
            [.. shared], [.. shared.Select(TextFold.Fold)], countryNames);
    }
}
