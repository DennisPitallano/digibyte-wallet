namespace DigiByte.Pay.Api.Services.Map;

/// <summary>What the public sees of a listing that shows only its area (specs/048 FR-017).</summary>
public static class MapArea
{
    public static string NameOf(FoundPlace place) =>
        place.Region.Length == 0 || place.Region == place.Name ? $"Near {place.Name}" : $"Near {place.Name}, {place.Region}";

    /// <summary>The cell's centre and the town nearest to that centre, not to the real point, which would give a hint.</summary>
    public static (double Lat, double Lon, string Name) Of(PlaceIndex places, double lat, double lon)
    {
        var centre = AreaGrid.CentreOf(lat, lon);
        return (centre.Lat, centre.Lon, NameOf(places.Nearest(centre.Lat, centre.Lon)));
    }
}
