using DigiByte.Pay.Api.Services.Map;

namespace DigiByte.Pay.Api.Tests;

/// <summary>Finding a town without asking anyone else (specs/048 FR-002, FR-037, research R4).</summary>
public class MapPlaceIndexTests : IClassFixture<PlaceIndex>
{
    private readonly PlaceIndex _places;

    public MapPlaceIndexTests(PlaceIndex places) => _places = places;

    [Theory]
    [InlineData("Munich")]
    [InlineData("münchen")]
    [InlineData("MUNCHEN")]
    [InlineData("  münchen  ")]
    public void A_town_is_found_in_any_spelling(string query)
    {
        var first = _places.Search(query)[0];
        Assert.Equal(("DE", "Europe/Berlin", "Bavaria"), (first.Country, first.TimeZone, first.Region));
        Assert.InRange(first.Lat, 48, 48.3);
        Assert.InRange(first.Lon, 11.4, 11.7);
    }

    [Theory]
    [InlineData("東京", "JP")]
    [InlineData("Москва", "RU")]
    [InlineData("saint denis", "RE")]
    [InlineData("São Paulo", "BR")]
    [InlineData("lodz", "PL")]
    public void Other_scripts_hyphens_and_accents_work(string query, string country) =>
        Assert.Contains(_places.Search(query), p => p.Country == country);

    [Fact]
    public void Larger_towns_come_first_and_there_are_at_most_eight()
    {
        var paris = _places.Search("paris");
        Assert.Equal("FR", paris[0].Country);
        Assert.Contains(paris, p => p.Country == "US");
        Assert.True(_places.Search("san").Count == PlaceIndex.MaxResults);
        Assert.Equal(paris.Count, paris.Distinct().Count());
    }

    [Fact]
    public void A_full_name_beats_a_longer_one()
    {
        // Ulm is smaller than several towns whose names start with "ulm" in some language.
        Assert.Equal("Ulm", _places.Search("ulm")[0].Name);
    }

    [Theory]
    [InlineData("Paris, Texas")]
    [InlineData("paris, us")]
    [InlineData("Paris, United States")]
    public void What_follows_a_comma_narrows_it_down(string query)
    {
        var found = _places.Search(query);
        Assert.NotEmpty(found);
        Assert.All(found, p => Assert.Equal("US", p.Country));
    }

    [Fact]
    public void Countries_are_found_and_marked()
    {
        var country = _places.Search("Philippines")[0];
        Assert.True(country.IsCountry);
        Assert.Equal("PH", country.Country);
        Assert.InRange(country.Lat, 5, 20);
        Assert.Null(country.TimeZone);
    }

    [Theory]
    [InlineData("")]
    [InlineData(" a ")]
    [InlineData("--")]
    [InlineData("\n\n\n")]
    [InlineData("zzzzqqqq")]
    [InlineData("a, b, c")]
    public void Too_short_or_unknown_finds_nothing(string query) => Assert.Empty(_places.Search(query));

    [Fact]
    public void Too_long_is_refused()
    {
        Assert.False(PlaceIndex.IsValidQuery(new string('a', 61)));
        Assert.False(PlaceIndex.IsValidQuery("a"));
        Assert.False(PlaceIndex.IsValidQuery(null));
        Assert.True(PlaceIndex.IsValidQuery("ab"));
        Assert.True(PlaceIndex.IsValidQuery("東京"));
        Assert.Empty(_places.Search(new string('a', 61)));
    }

    [Theory]
    [InlineData(14.6, 121.0, "PH", "Asia/Manila")]
    [InlineData(47.557, 7.61, "CH", "Europe/Zurich")]
    [InlineData(-17.8, -179.99, "FJ", "Pacific/Fiji")]
    public void The_nearest_town_gives_country_and_time_zone(double lat, double lon, string country, string zone)
    {
        var place = _places.Nearest(lat, lon);
        Assert.Equal((country, zone), (place.Country, place.TimeZone));
        Assert.False(place.IsCountry);
    }

    [Fact]
    public void Every_time_zone_is_known_here()
    {
        // Windows has no match for these; the live server runs Linux, which knows them all.
        string[] missing = OperatingSystem.IsWindows() ? ["Asia/Urumqi", "America/Ciudad_Juarez", "America/Coyhaique"] : [];
        Assert.All(_places.TimeZones.Except(missing), z => Assert.True(TimeZoneInfo.TryFindSystemTimeZoneById(z, out _), z));
    }
}
