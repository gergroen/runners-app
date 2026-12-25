using RunnersApp.Core.Tracks;

namespace RunnersApp.Core.Routes;

/// <summary>Een omgeving waarvan de paden en de kaart op het apparaat staan, om zonder internet te kunnen tekenen.</summary>
public sealed record OfflineArea
{
    /// <summary>Breedte en hoogte. Genoeg voor een lange duurloop vanuit het midden, en in de stad ongeveer 20 MB.</summary>
    public const double SizeMeters = 10_000;

    /// <summary>Een stap scherper maakt het vier keer zo groot. Wie verder inzoomt, ziet deze tegels vergroot.</summary>
    public const int MaxZoom = 15;

    private const int MinZoom = 10;

    public required Guid Id { get; init; }

    public required string Name { get; init; }

    /// <summary>Breedtegraad van het midden.</summary>
    public required double Latitude { get; init; }

    /// <summary>Lengtegraad van het midden.</summary>
    public required double Longitude { get; init; }

    public required DateOnly SavedOn { get; init; }

    public long Bytes { get; init; }

    /// <summary><c>false</c> als het ophalen halverwege stopte.</summary>
    public bool IsComplete { get; init; }

    public TrackPoint SouthWest => new(Latitude - HalfLatitude, Longitude - HalfLongitude);

    public TrackPoint NorthEast => new(Latitude + HalfLatitude, Longitude + HalfLongitude);

    private static double HalfLatitude => SizeMeters / 2 / 111_195;

    private double HalfLongitude => HalfLatitude / Math.Cos(double.DegreesToRadians(Latitude));

    public bool Contains(TrackPoint point) =>
        Math.Abs(point.Latitude - Latitude) <= HalfLatitude && Math.Abs(point.Longitude - Longitude) <= HalfLongitude;

    public IReadOnlyList<PathTile> PathTiles() => [.. Tiles(MaxZoom).Select(t => new PathTile(t.X, t.Y))];

    public IReadOnlyList<MapTile> MapTiles() => [.. Enumerable.Range(MinZoom, MaxZoom - MinZoom + 1).SelectMany(Tiles)];

    private IEnumerable<MapTile> Tiles(int zoom)
    {
        var perPixel = (1 << zoom) / (double)WebMercator.TileSize;
        var (left, bottom) = WebMercator.FromPoint(SouthWest);
        var (right, top) = WebMercator.FromPoint(NorthEast);
        for (var y = (int)(top * perPixel); y <= (int)(bottom * perPixel); y++)
        {
            for (var x = (int)(left * perPixel); x <= (int)(right * perPixel); x++)
            {
                yield return new MapTile(zoom, x, y, 0, 0);
            }
        }
    }
}
