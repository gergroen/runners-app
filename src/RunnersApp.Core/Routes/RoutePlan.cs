using RunnersApp.Core.Tracks;

namespace RunnersApp.Core.Routes;

public enum LegKind
{
    /// <summary>Over wegen en paden.</summary>
    Paths,

    /// <summary>Recht op het punt af.</summary>
    Straight,

    /// <summary>Een lijn die al vastligt, bijvoorbeeld uit een GPX-bestand of de weg terug.</summary>
    Fixed,
}

public enum LegProblem
{
    None,

    /// <summary>Er is geen weg of pad gevonden; de lijn is nu recht.</summary>
    NoPath,

    /// <summary>De paden waren niet op te halen; de lijn is nu recht.</summary>
    Unavailable,
}

/// <summary>Een punt dat de loper op de kaart zette, met de lijn van het vorige punt hiernaartoe.</summary>
public sealed record RouteStop(TrackPoint Position, LegKind Leg = LegKind.Paths)
{
    /// <summary>De lijn hiernaartoe, inclusief beide uiteinden. Leeg bij het startpunt en zolang hij nog berekend moet worden.</summary>
    public IReadOnlyList<TrackPoint> Line { get; init; } = [];

    public LegProblem Problem { get; init; }

    /// <summary>Wist de lijn, zodat hij opnieuw berekend wordt.</summary>
    internal RouteStop Reset() => this with { Line = [], Problem = LegProblem.None, Leg = Leg == LegKind.Fixed ? LegKind.Paths : Leg };
}

/// <summary>
/// Een route in aanbouw. Elke bewerking geeft een nieuwe route, dus ongedaan maken is terug naar de
/// vorige. Nieuwe lijnen rekent <see cref="RoutePlanner"/> daarna uit.
/// </summary>
public sealed class RoutePlan
{
    /// <summary>Een ingelezen lijn krijgt om de zoveel meter een punt, zodat verslepen alleen dat stuk verandert.</summary>
    private const double ImportedLegMeters = 1000;

    private readonly Lazy<Track> _track;

    private RoutePlan(IReadOnlyList<RouteStop> stops)
    {
        Stops = stops;
        _track = new Lazy<Track>(BuildTrack);
    }

    public static RoutePlan Empty { get; } = new([]);

    public IReadOnlyList<RouteStop> Stops { get; }

    /// <summary>De hele lijn. Een stuk dat nog berekend wordt, is zolang recht.</summary>
    public Track Track => _track.Value;

    public bool IsComplete => Stops.Skip(1).All(s => s.Line.Count > 0);

    internal static RoutePlan Of(IReadOnlyList<RouteStop> stops) => new(stops);

    /// <exception cref="FormatException">Een bewaarde lijn is beschadigd.</exception>
    public static RoutePlan Load(IReadOnlyList<SavedStop> stops) => new([.. stops.Select(s => s.ToStop())]);

    public IReadOnlyList<SavedStop> Save() =>
    [
        .. Stops.Select(s => new SavedStop(
            s.Position.Latitude,
            s.Position.Longitude,
            s.Leg,
            s.Line.Count == 0 ? null : TrackCodec.Encode(new Track(s.Line)))),
    ];

    /// <summary>Maakt van een bestaande lijn een route die je verder kunt tekenen.</summary>
    public static RoutePlan FromTrack(Track track)
    {
        if (track.Points.Count < 2)
        {
            return Empty;
        }

        List<TrackPoint> points = [.. track.Points.Select(Bare)];
        var stops = new List<RouteStop> { new(points[0], LegKind.Fixed) };
        var legs = Math.Max(1, (int)Math.Round(track.DistanceMeters / ImportedLegMeters));
        var legMeters = Meters(points) / legs;
        for (var leg = 1; leg < legs; leg++)
        {
            var (line, rest) = SplitLine(points, legMeters);
            stops.Add(new RouteStop(line[^1], LegKind.Fixed) { Line = line });
            points = rest;
        }

        stops.Add(new RouteStop(points[^1], LegKind.Fixed) { Line = points });
        return new RoutePlan(stops);
    }

    public RoutePlan Add(TrackPoint position, LegKind leg) => new([.. Stops, new RouteStop(Bare(position), leg)]);

    public RoutePlan Remove(int index)
    {
        List<RouteStop> stops = [.. Stops];
        stops.RemoveAt(index);
        if (index < stops.Count)
        {
            stops[index] = stops[index].Reset();
        }

        return new RoutePlan(stops);
    }

    public RoutePlan Move(int index, TrackPoint position)
    {
        RouteStop[] stops = [.. Stops];
        stops[index] = stops[index].Reset() with { Position = Bare(position) };
        if (index + 1 < stops.Length)
        {
            stops[index + 1] = stops[index + 1].Reset();
        }

        return new RoutePlan(stops);
    }

    /// <summary>Zet een extra punt halverwege de lijn naar <paramref name="index"/>, om die daar te kunnen verslepen.</summary>
    public RoutePlan Split(int index)
    {
        var stop = Stops[index];
        IReadOnlyList<TrackPoint> whole = stop.Line.Count > 0 ? stop.Line : [Stops[index - 1].Position, stop.Position];
        var (first, second) = SplitLine(whole, Meters(whole) / 2);
        return new RoutePlan(
        [
            .. Stops.Take(index),
            stop with { Position = first[^1], Line = first },
            stop with { Line = second },
            .. Stops.Skip(index + 1),
        ]);
    }

    public RoutePlan ChangeLeg(int index, LegKind leg)
    {
        RouteStop[] stops = [.. Stops];
        stops[index] = stops[index].Reset() with { Leg = leg };
        return new RoutePlan(stops);
    }

    /// <summary>Probeert stukken opnieuw waarvan de paden niet op te halen waren.</summary>
    public RoutePlan Retry() => new([.. Stops.Select(s => s.Problem == LegProblem.Unavailable ? s.Reset() : s)]);

    public RoutePlan BackToStart(LegKind leg) => Add(Stops[0].Position, leg);

    /// <summary>Loopt dezelfde weg terug naar de start.</summary>
    public RoutePlan OutAndBack() =>
        new([.. Stops, new RouteStop(Stops[0].Position, LegKind.Fixed) { Line = [.. Track.Points.Reverse()] }]);

    public RoutePlan Reverse()
    {
        var stops = new List<RouteStop>();
        for (var i = Stops.Count - 1; i >= 0; i--)
        {
            // De lijn hoort bij het stuk tussen twee punten, dus die komt van het punt erna.
            var leg = i == Stops.Count - 1 ? Stops[i] with { Line = [], Problem = LegProblem.None } : Stops[i + 1];
            stops.Add(leg with { Position = Stops[i].Position, Line = [.. leg.Line.Reverse()] });
        }

        return new RoutePlan(stops);
    }

    private Track BuildTrack()
    {
        var points = new List<TrackPoint>();
        foreach (var stop in Stops)
        {
            foreach (var point in stop.Line.Count > 0 ? stop.Line : [stop.Position])
            {
                if (points.Count == 0 || Geo.Distance(points[^1], point) > 0.05)
                {
                    points.Add(point);
                }
            }
        }

        return new Track(points);
    }

    private static TrackPoint Bare(TrackPoint point) => new(point.Latitude, point.Longitude);

    private static double Meters(IReadOnlyList<TrackPoint> points) => new Track(points).DistanceMeters;

    private static (List<TrackPoint> First, List<TrackPoint> Second) SplitLine(IReadOnlyList<TrackPoint> points, double meters)
    {
        var walked = 0d;
        for (var i = 1; i < points.Count; i++)
        {
            var step = Geo.Distance(points[i - 1], points[i]);
            if (walked + step >= meters && step > 0)
            {
                var part = (meters - walked) / step;
                var middle = new TrackPoint(
                    double.Lerp(points[i - 1].Latitude, points[i].Latitude, part),
                    double.Lerp(points[i - 1].Longitude, points[i].Longitude, part));
                return ([.. points.Take(i), middle], [middle, .. points.Skip(i)]);
            }

            walked += step;
        }

        return ([.. points], [points[^1], points[^1]]);
    }
}
