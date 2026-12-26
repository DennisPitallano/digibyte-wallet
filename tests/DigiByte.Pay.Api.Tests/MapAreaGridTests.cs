using DigiByte.Pay.Api.Services.Map;

namespace DigiByte.Pay.Api.Tests;

/// <summary>The approximate area shown for people working from home (specs/048 FR-016, FR-017, research R6).</summary>
public class MapAreaGridTests
{
    private static double Km(double lat1, double lon1, double lat2, double lon2)
    {
        static double R(double d) => d * Math.PI / 180;
        var a = Math.Pow(Math.Sin(R(lat2 - lat1) / 2), 2) + Math.Cos(R(lat1)) * Math.Cos(R(lat2)) * Math.Pow(Math.Sin(R(lon2 - lon1) / 2), 2);
        return 2 * 6371 * Math.Asin(Math.Min(1, Math.Sqrt(a)));
    }

    [Fact]
    public void Two_places_in_one_cell_give_the_same_point_every_time()
    {
        var centre = AreaGrid.CentreOf(52.52, 13.405);
        Assert.Equal(centre, AreaGrid.CentreOf(52.52, 13.405));
        Assert.Equal(centre, AreaGrid.CentreOf(centre.Lat + 0.004, centre.Lon - 0.006));
        Assert.Equal(centre, AreaGrid.CentreOf(centre.Lat, centre.Lon));
    }

    [Fact]
    public void The_point_shown_is_never_far_away_and_does_not_follow_the_real_one()
    {
        var random = new Random(48);
        for (var i = 0; i < 20_000; i++)
        {
            double lat = random.NextDouble() * 178 - 89, lon = random.NextDouble() * 360 - 180;
            var (cLat, cLon) = AreaGrid.CentreOf(lat, lon);
            Assert.InRange(Km(lat, lon, cLat, cLon), 0, 0.82);
        }
    }

    [Theory]
    [InlineData(0.003)]
    [InlineData(45.003)]
    [InlineData(-70.003)]
    public void Cells_are_about_a_kilometre_wide_everywhere(double lat)
    {
        // Walk east in small steps and measure how far apart the centres are.
        var centres = Enumerable.Range(0, 20_000).Select(i => AreaGrid.CentreOf(lat, 10 + i * 0.0001)).Distinct().ToList();
        for (var i = 1; i < centres.Count; i++)
            Assert.InRange(Km(centres[i - 1].Lat, centres[i - 1].Lon, centres[i].Lat, centres[i].Lon), 1.0, 1.2);
    }

    [Theory]
    [InlineData(90, 0)]
    [InlineData(-90, 180)]
    [InlineData(89.9999, -180)]
    [InlineData(-17.7, 180)]
    [InlineData(-17.7, -180)]
    [InlineData(0, 0)]
    public void Poles_and_the_date_line_give_valid_points(double lat, double lon)
    {
        var (cLat, cLon) = AreaGrid.CentreOf(lat, lon);
        Assert.InRange(cLat, -90, 90);
        Assert.InRange(cLon, -180, 180);
        Assert.InRange(Km(lat, lon, cLat, cLon), 0, 0.82);
    }

    [Fact]
    public void Both_sides_of_the_date_line_are_one_place() =>
        Assert.Equal(AreaGrid.CentreOf(-17.7, 180), AreaGrid.CentreOf(-17.7, -180));
}
