namespace RunnersApp.Core.Tracks;

/// <summary>De projectie van webkaarten. Bij zoom 0 past de hele wereld in een tegel van 256 pixels.</summary>
public static class WebMercator
{
    public const int TileSize = 256;

    public static (double X, double Y) FromPoint(TrackPoint point)
    {
        var sin = Math.Clamp(Math.Sin(double.DegreesToRadians(point.Latitude)), -0.9999, 0.9999);
        return (
            (point.Longitude + 180) / 360 * TileSize,
            (0.5 - (Math.Log((1 + sin) / (1 - sin)) / (4 * Math.PI))) * TileSize);
    }

    public static TrackPoint ToPoint(double x, double y) => new(
        double.RadiansToDegrees(Math.Atan(Math.Sinh(Math.PI * (1 - (2 * y / TileSize))))),
        (x / TileSize * 360) - 180);
}
