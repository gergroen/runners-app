namespace RunnersApp.Core.Tracks;

/// <param name="Latitude">Breedtegraad in graden (WGS84).</param>
/// <param name="Longitude">Lengtegraad in graden (WGS84).</param>
/// <param name="Elevation">Hoogte in meters.</param>
/// <param name="Time">Tijdstip van de meting.</param>
/// <param name="StartsSegment">Begin van een nieuw stuk: de sprong hiernaartoe telt niet als afstand.</param>
/// <param name="HeartRate">Hartslag in slagen per minuut, als een horloge die mat.</param>
public readonly record struct TrackPoint(
    double Latitude,
    double Longitude,
    double? Elevation = null,
    DateTimeOffset? Time = null,
    bool StartsSegment = false,
    int? HeartRate = null);

public static class Geo
{
    private const double EarthRadiusMeters = 6_371_008.8;

    /// <summary>Afstand over de aardbol (haversine).</summary>
    public static double Distance(TrackPoint a, TrackPoint b)
    {
        var lat1 = double.DegreesToRadians(a.Latitude);
        var lat2 = double.DegreesToRadians(b.Latitude);
        var sinLat = Math.Sin((lat2 - lat1) / 2);
        var sinLon = Math.Sin(double.DegreesToRadians(b.Longitude - a.Longitude) / 2);
        var h = (sinLat * sinLat) + (Math.Cos(lat1) * Math.Cos(lat2) * sinLon * sinLon);
        return 2 * EarthRadiusMeters * Math.Asin(Math.Min(1, Math.Sqrt(h)));
    }

    public static bool IsValid(double latitude, double longitude) =>
        double.IsFinite(latitude) && double.IsFinite(longitude)
        && Math.Abs(latitude) <= 90 && Math.Abs(longitude) <= 180;
}
