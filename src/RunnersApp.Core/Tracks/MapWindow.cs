using System.Globalization;
using System.Text;

namespace RunnersApp.Core.Tracks;

/// <summary>
/// Het stuk kaart dat in beeld is op een kaart die je kunt verschuiven en zoomen. Het midden staat in
/// kaartpixels bij zoom 0 (<see cref="WebMercator"/>), alle andere maten in pixels op het scherm.
/// </summary>
public sealed record MapWindow(double CenterX, double CenterY, double Zoom, double Width, double Height)
{
    public const double MinZoom = 7;
    public const double MaxZoom = 19;

    private const double MaxFitZoom = 17;

    /// <summary>Kleinere stapjes zie je niet en maken de tekening alleen maar zwaarder.</summary>
    private const double MinStepPixels = 1.5;

    private double Scale => Math.Pow(2, Zoom);

    public TrackPoint Center => WebMercator.ToPoint(CenterX, CenterY);

    public double MetersPerPixel =>
        40_075_017 * Math.Cos(double.DegreesToRadians(Center.Latitude)) / (WebMercator.TileSize * Scale);

    public static MapWindow Around(TrackPoint center, double zoom, double width, double height)
    {
        var (x, y) = WebMercator.FromPoint(center);
        return new MapWindow(x, y, Math.Clamp(zoom, MinZoom, MaxZoom), width, height);
    }

    /// <summary>Kiest het beeld waar alle punten in passen; zonder punten is dat heel Nederland.</summary>
    /// <param name="points">Wat er in beeld moet.</param>
    /// <param name="width">Breedte van het beeld.</param>
    /// <param name="height">Hoogte van het beeld.</param>
    /// <param name="padding">Ruimte rond de punten.</param>
    /// <param name="bottom">Extra ruimte onderaan, voor wat er over de kaart heen staat.</param>
    public static MapWindow Fit(IReadOnlyCollection<TrackPoint> points, double width, double height, double padding = 40, double bottom = 0)
    {
        if (points.Count == 0)
        {
            return Around(new TrackPoint(52.15, 5.3), MinZoom, width, height);
        }

        var world = points.Select(WebMercator.FromPoint).ToList();
        var (minX, maxX) = (world.Min(p => p.X), world.Max(p => p.X));
        var (minY, maxY) = (world.Min(p => p.Y), world.Max(p => p.Y));
        var scale = Math.Min(
            Math.Max(1, width - (2 * padding)) / Math.Max(1e-9, maxX - minX),
            Math.Max(1, height - (2 * padding) - bottom) / Math.Max(1e-9, maxY - minY));
        var zoom = Math.Clamp(Math.Log2(scale), MinZoom, MaxFitZoom);
        return new MapWindow(
            (minX + maxX) / 2,
            ((minY + maxY) / 2) + (bottom / 2 / Math.Pow(2, zoom)),
            zoom,
            width,
            height);
    }

    public (double X, double Y) Project(TrackPoint point)
    {
        var (x, y) = WebMercator.FromPoint(point);
        return (((x - CenterX) * Scale) + (Width / 2), ((y - CenterY) * Scale) + (Height / 2));
    }

    public TrackPoint Unproject(double x, double y) =>
        WebMercator.ToPoint(CenterX + ((x - (Width / 2)) / Scale), CenterY + ((y - (Height / 2)) / Scale));

    /// <summary>Verwerkt een gebaar dat elk beeldpunt <c>p</c> naar <c>p * scale + (x, y)</c> bracht.</summary>
    public MapWindow Transform(double scale, double x, double y) => this with
    {
        CenterX = CenterX + ((((Width / 2) - x) / scale) - (Width / 2)) / Scale,
        CenterY = CenterY + ((((Height / 2) - y) / scale) - (Height / 2)) / Scale,
        Zoom = Math.Clamp(Zoom + Math.Log2(scale), MinZoom, MaxZoom),
    };

    /// <summary>Zoomt in of uit, waarbij het gegeven beeldpunt op zijn plek blijft.</summary>
    public MapWindow ZoomTo(double zoom, double x, double y)
    {
        var scale = Math.Pow(2, Math.Clamp(zoom, MinZoom, MaxZoom) - Zoom);
        return Transform(scale, x - (x * scale), y - (y * scale));
    }

    public MapWindow CenterOn(TrackPoint point)
    {
        var (x, y) = WebMercator.FromPoint(point);
        return this with { CenterX = x, CenterY = y };
    }

    /// <summary>
    /// Hoe ver een tekening voor een ander beeld met dezelfde zoom moet opschuiven om hier te kloppen. Zo hoeft een
    /// kaart die met de loper meeloopt niet elke seconde opnieuw getekend te worden.
    /// </summary>
    public (double X, double Y) ShiftFrom(MapWindow drawn)
    {
        var ((left, top), (drawnLeft, drawnTop)) = (Corner, drawn.Corner);
        return (drawnLeft - left, drawnTop - top);
    }

    /// <summary>De linkerbovenhoek in kaartpixels bij deze zoom.</summary>
    private (double Left, double Top) Corner => ((CenterX * Scale) - (Width / 2), (CenterY * Scale) - (Height / 2));

    /// <param name="margin">Zoveel pixels buiten beeld ook meenemen, zodat verschuiven niet meteen een leeg vlak toont.</param>
    /// <param name="maxZoom">Scherpere tegels zijn er niet; deze worden dan vergroot.</param>
    /// <param name="drawn">Het beeld waarvoor getekend wordt, als dat een ander is (<see cref="ShiftFrom"/>).</param>
    /// <returns>De tegels en de maat waarop ze getekend worden.</returns>
    public (double Size, IReadOnlyList<MapTile> Tiles) Tiles(double margin = 0, int maxZoom = (int)MaxZoom, MapWindow? drawn = null)
    {
        var zoom = Math.Min((int)Math.Round(Zoom), maxZoom);
        var size = WebMercator.TileSize * Math.Pow(2, Zoom - zoom);
        var (left, top) = Corner;
        var (drawnLeft, drawnTop) = (drawn ?? this).Corner;
        var count = 1 << zoom;
        var tiles = new List<MapTile>();
        for (var y = Math.Max(0, (int)Math.Floor((top - margin) / size)); y < count && y * size < top + Height + margin; y++)
        {
            for (var x = Math.Max(0, (int)Math.Floor((left - margin) / size)); x < count && x * size < left + Width + margin; x++)
            {
                tiles.Add(new MapTile(zoom, x, y, (x * size) - drawnLeft, (y * size) - drawnTop));
            }
        }

        return (size, tiles);
    }

    /// <summary>De lijn als SVG-pad, zonder punten die op het scherm samenvallen.</summary>
    public string Path(IReadOnlyList<TrackPoint> points) => Path(points, 0, points.Count - 1);

    /// <summary>Een deel van de lijn, van punt <paramref name="first"/> tot en met <paramref name="last"/>.</summary>
    public string Path(IReadOnlyList<TrackPoint> points, int first, int last)
    {
        var path = new StringBuilder();
        (double X, double Y) previous = default;
        for (var i = first; i <= last; i++)
        {
            var (x, y) = Project(points[i]);
            var starts = i == first || points[i].StartsSegment;
            var ends = i == last || points[i + 1].StartsSegment;
            if (!starts && !ends && Math.Abs(x - previous.X) < MinStepPixels && Math.Abs(y - previous.Y) < MinStepPixels)
            {
                continue;
            }

            path.Append(CultureInfo.InvariantCulture, $"{(starts ? 'M' : 'L')}{x:0.#} {y:0.#}");
            previous = (x, y);
        }

        return path.ToString();
    }
}
