namespace DigiByte.Pay.Api.Services.Map;

/// <summary>
/// The public point of a listing that shows only its area: the centre of a fixed grid cell about 1 km wide (specs/048 research
/// R6). The same place always gives the same point, so publishing again reveals nothing more; a random shift would average out.
/// </summary>
public static class AreaGrid
{
    private const double RowHeight = 0.01; // degrees of latitude, about 1.1 km
    private const int Rows = 18_000;

    public static (double Lat, double Lon) CentreOf(double lat, double lon)
    {
        var row = Math.Clamp((int)Math.Floor((lat + 90) / RowHeight), 0, Rows - 1);
        var centreLat = (row + 0.5) * RowHeight - 90;
        // Fewer cells towards the poles keeps them equally wide. A whole number of them closes the circle at the date line.
        var cells = Math.Max(1, (int)Math.Round(360 / RowHeight * Math.Cos(centreLat * Math.PI / 180)));
        var column = (int)Math.Floor((lon + 180) / 360 * cells) % cells;
        if (column < 0) column += cells;
        return (Math.Round(centreLat, 5), Math.Round((column + 0.5) * 360 / cells - 180, 5));
    }
}
