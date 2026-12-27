using System.Linq.Expressions;
using DigiByte.Pay.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace DigiByte.Pay.Api.Services.Map;

/// <summary>Something that may be the same business as another one. Holds only what is public, or what operators may see.</summary>
/// <param name="Kind"><c>store</c> or <c>place</c>.</param>
/// <param name="State">For operators: <c>published</c> or <c>hidden</c> for a store, the status of a place.</param>
/// <param name="Approx">It shows only its area, so its public point may be up to <see cref="PlaceMatcher.AreaKm"/> from where it is.</param>
/// <param name="Lat">Its public point; for a place without a pin, null.</param>
public sealed record MapMatch(string Id, string Kind, string Name, string Cat, string? Address, string Cc, string State, double? Lat, double? Lon,
    double TownLat, double TownLon, bool Approx);

/// <summary>Whether two entries on the map are the same business (specs/048 data-model, "Same place?"): a similar name, close by.</summary>
public static class PlaceMatcher
{
    /// <summary>Around the town's centre, when a place is suggested.</summary>
    public const double TownKm = 15;
    /// <summary>Around the pin, when an operator approves it.</summary>
    public const double PinKm = 0.2;
    /// <summary>From the centre of an area to its corner (<see cref="AreaGrid"/>).</summary>
    public const double AreaKm = 0.8;

    /// <summary>
    /// Without case, accents or punctuation: the same, all words of one in the other ("Corner Cafe", "Corner Cafe Berlin"), or a typing
    /// mistake apart. A match only asks a question, so it is better to find one too many.
    /// </summary>
    public static bool SimilarNames(string a, string b) => SimilarFolded(TextFold.Fold(a), TextFold.Fold(b));

    private static bool SimilarFolded(string a, string b)
    {
        if (a.Length == 0 || b.Length == 0) return false;
        var (shorter, longer) = (a.Replace(" ", ""), b.Replace(" ", ""));
        if (shorter.Length > longer.Length) (shorter, longer) = (longer, shorter);
        if (shorter == longer) return true;
        if (shorter.Length < 4) return false;
        var (wordsA, wordsB) = (a.Split(' '), b.Split(' '));
        if (wordsA.All(wordsB.Contains) || wordsB.All(wordsA.Contains)) return true;
        var allowed = shorter.Length >= 10 ? 2 : shorter.Length >= 5 ? 1 : 0;
        return longer.Length - shorter.Length <= allowed && Distance(shorter, longer) <= allowed;
    }

    private static int Distance(string a, string b)
    {
        var row = Enumerable.Range(0, b.Length + 1).ToArray();
        for (var i = 1; i <= a.Length; i++)
        {
            var diagonal = row[0];
            row[0] = i;
            for (var j = 1; j <= b.Length; j++)
                (diagonal, row[j]) = (row[j], Math.Min(Math.Min(row[j], row[j - 1]) + 1, diagonal + (a[i - 1] == b[j - 1] ? 0 : 1)));
        }
        return row[b.Length];
    }

    public static double Km(double lat1, double lon1, double lat2, double lon2)
    {
        const double radians = Math.PI / 180;
        var h = Math.Pow(Math.Sin((lat2 - lat1) * radians / 2), 2)
            + Math.Cos(lat1 * radians) * Math.Cos(lat2 * radians) * Math.Pow(Math.Sin((lon2 - lon1) * radians / 2), 2);
        return 2 * 6371 * Math.Asin(Math.Min(1, Math.Sqrt(h)));
    }

    /// <summary>Those with a similar name within a distance of a point, closest first. One without a pin counts as in its town's centre,
    /// and one that shows only its area is looked for in the whole area.</summary>
    public static List<MapMatch> Similar(IEnumerable<MapMatch> all, string name, double lat, double lon, double km)
    {
        var folded = TextFold.Fold(name);
        return all.Select(m => (Match: m, Km: Km(lat, lon, m.Lat ?? m.TownLat, m.Lon ?? m.TownLon)))
            .Where(x => x.Km <= km + (x.Match.Approx ? AreaKm : 0) && SimilarFolded(folded, TextFold.Fold(x.Match.Name)))
            .OrderBy(x => x.Km).ThenBy(x => x.Match.Id, StringComparer.Ordinal).Select(x => x.Match).ToList();
    }

    /// <summary>What any visitor can see on the map, so asking about it tells them nothing new. Areas count by their public point.</summary>
    public static async Task<List<MapMatch>> PublicAsync(DigiPayDbContext db, DateTime now, bool asOperator, double lat, double km, CancellationToken ct)
    {
        // A degree of latitude is 111 km everywhere; the rest is checked exactly afterwards.
        var (south, north) = (lat - km / 110, lat + km / 110);
        var stores = await MapVisibility.Listings(db, asOperator).Where(l => l.PublicLon != null && l.PublicLat >= south && l.PublicLat <= north).Select(Store).ToListAsync(ct);
        var places = await MapVisibility.Places(db, now, asOperator).Where(p => p.Lat >= south && p.Lat <= north).Select(Place).ToListAsync(ct);
        return [.. stores, .. places];
    }

    /// <summary>Everything an operator should know of: also waiting, removed and replaced places, and hidden listings.</summary>
    public static async Task<List<MapMatch>> AllAsync(DigiPayDbContext db)
    {
        var stores = await MapVisibility.Listings(db, asOperator: true).Where(l => l.PublicLat != null && l.PublicLon != null).Select(Store).ToListAsync();
        var hidden = await db.MapListings.AsNoTracking().Where(l => l.HiddenAt != null && l.PublicLat != null && l.PublicLon != null).Select(Store).ToListAsync();
        var places = await db.MapPlaces.AsNoTracking().Where(p => p.Status != MapPlaceStatus.Rejected).Select(Place).ToListAsync();
        return [.. stores, .. hidden, .. places];
    }

    private static readonly Expression<Func<MapListing, MapMatch>> Store = l => new MapMatch(
        l.Id, "store", l.Name, l.Category, l.PublicAddress, l.Country, l.HiddenAt != null ? "hidden" : "published", l.PublicLat, l.PublicLon, l.PublicLat ?? 0, l.PublicLon ?? 0, l.Approximate);

    private static readonly Expression<Func<MapPlace, MapMatch>> Place = p => new MapMatch(
        p.Id, "place", p.Name, p.Category, p.Address, p.Country, p.Status, p.Lat, p.Lon, p.TownLat, p.TownLon, false);
}
