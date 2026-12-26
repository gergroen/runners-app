namespace RunnersApp.Core.Tracks;

public readonly record struct MapTile(int Zoom, int X, int Y, double Left, double Top);

/// <summary>
/// Past een spoor in een kaartbeeld (Web Mercator, tegels van 256 pixels). Zo tekent de app
/// kaarten als gewone SVG, zonder kaartbibliotheek in JavaScript.
/// </summary>
public sealed class MapView
{
    public const int TileSize = WebMercator.TileSize;
    private const int MaxZoom = 17;

    private readonly double _left;
    private readonly double _top;

    private MapView(int zoom, double left, double top, double width, double height, IReadOnlyList<TrackPoint> points)
    {
        (Zoom, _left, _top, Width, Height) = (zoom, left, top, width, height);
        Points = [.. points.Select(p => (Project(p), p.StartsSegment))];

        // De open kaart van PDOK dekt alleen Nederland.
        InNetherlands = points.Count > 0
            && points.All(p => p.Latitude is > 50.7 and < 53.7 && p.Longitude is > 3.2 and < 7.3);
    }

    public int Zoom { get; }

    public double Width { get; }

    public double Height { get; }

    public bool InNetherlands { get; }

    public IReadOnlyList<((double X, double Y) Position, bool StartsSegment)> Points { get; }

    /// <param name="track">Het spoor dat erin moet passen.</param>
    /// <param name="width">Breedte van het beeld.</param>
    /// <param name="height">Hoogte van het beeld.</param>
    /// <param name="padding">Ruimte rond het spoor.</param>
    /// <param name="bottom">Extra ruimte onderaan, voor wat er over de kaart heen staat.</param>
    public static MapView Fit(Track track, double width, double height, double padding = 24, double bottom = 0)
    {
        var points = TrackEditing.Simplify(track, 3).Points;
        if (points.Count == 0)
        {
            return new MapView(0, 0, 0, width, height, []);
        }

        var world = points.Select(p => World(p, 0)).ToList();
        var (minX, maxX) = (world.Min(p => p.X), world.Max(p => p.X));
        var (minY, maxY) = (world.Min(p => p.Y), world.Max(p => p.Y));

        var zoom = MaxZoom;
        while (zoom > 0 && (((maxX - minX) * Math.Pow(2, zoom)) > width - (2 * padding)
            || ((maxY - minY) * Math.Pow(2, zoom)) > height - (2 * padding) - bottom))
        {
            zoom--;
        }

        // Zoomniveaus zijn hele stappen: verklein het venster zodat de route het beeld toch vult.
        var scale = Math.Pow(2, zoom);
        var fit = Math.Clamp(
            Math.Max((((maxX - minX) * scale) + (2 * padding)) / width, (((maxY - minY) * scale) + (2 * padding) + bottom) / height),
            0.5,
            1);
        var (viewWidth, viewHeight) = (width * fit, height * fit);
        return new MapView(
            zoom,
            ((minX + maxX) / 2 * scale) - (viewWidth / 2),
            ((minY + maxY) / 2 * scale) - ((viewHeight - bottom) / 2),
            viewWidth,
            viewHeight,
            points);
    }

    public IEnumerable<MapTile> Tiles()
    {
        var count = 1 << Zoom;
        for (var y = (int)Math.Floor(_top / TileSize); y * TileSize < _top + Height; y++)
        {
            for (var x = (int)Math.Floor(_left / TileSize); x * TileSize < _left + Width; x++)
            {
                if (x >= 0 && y >= 0 && x < count && y < count)
                {
                    yield return new MapTile(Zoom, x, y, (x * TileSize) - _left, (y * TileSize) - _top);
                }
            }
        }
    }

    private (double X, double Y) Project(TrackPoint point)
    {
        var (x, y) = World(point, Zoom);
        return (x - _left, y - _top);
    }

    private static (double X, double Y) World(TrackPoint point, int zoom)
    {
        var (x, y) = WebMercator.FromPoint(point);
        var scale = Math.Pow(2, zoom);
        return (x * scale, y * scale);
    }
}
