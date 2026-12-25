namespace RunnersApp.Core.Tracks;

public static class TrackEditing
{
    /// <summary>Horloges slaan soms een hoogte over; de vorige waarde is dan de beste schatting.</summary>
    internal static List<TrackPoint> FillElevation(List<TrackPoint> points)
    {
        var last = points.Find(p => p.Elevation is not null).Elevation;
        if (last is null)
        {
            return points;
        }

        for (var i = 0; i < points.Count; i++)
        {
            last = points[i].Elevation ?? last;
            points[i] = points[i] with { Elevation = last };
        }

        return points;
    }

    private const double MetersPerDegree = 111_195;

    /// <summary>Laat punten weg die minder dan <paramref name="toleranceMeters"/> aan de lijn toevoegen (Douglas-Peucker).</summary>
    public static Track Simplify(Track track, double toleranceMeters)
    {
        var points = track.Points;
        if (points.Count < 3)
        {
            return track;
        }

        var keep = new bool[points.Count];
        for (var start = 0; start < points.Count;)
        {
            var end = start + 1;
            while (end < points.Count && !points[end].StartsSegment)
            {
                end++;
            }

            SimplifySegment(points, start, end - 1, toleranceMeters, keep);
            start = end;
        }

        return new Track(points.Where((_, i) => keep[i]));
    }

    /// <summary>
    /// Verwijdert alles binnen <paramref name="radiusMeters"/> van start en finish, ook als de
    /// route daar halverwege langskomt, zodat een gedeelde route niet bij de voordeur begint.
    /// </summary>
    public static Track HideEnds(Track track, double radiusMeters)
    {
        if (track.Points.Count == 0)
        {
            return track;
        }

        var first = track.Points[0];
        var last = track.Points[^1];
        var result = new List<TrackPoint>();
        var skipped = false;
        foreach (var point in track.Points)
        {
            if (Geo.Distance(first, point) < radiusMeters || Geo.Distance(last, point) < radiusMeters)
            {
                skipped = true;
                continue;
            }

            result.Add(skipped && result.Count > 0 ? point with { StartsSegment = true } : point);
            skipped = false;
        }

        return new Track(result);
    }

    private static void SimplifySegment(IReadOnlyList<TrackPoint> points, int first, int last, double tolerance, bool[] keep)
    {
        keep[first] = keep[last] = true;
        var stack = new Stack<(int First, int Last)>();
        stack.Push((first, last));
        while (stack.TryPop(out var range))
        {
            var farthest = -1;
            var distance = tolerance;
            for (var i = range.First + 1; i < range.Last; i++)
            {
                var d = DistanceToLine(points[i], points[range.First], points[range.Last]);
                if (d > distance)
                {
                    (farthest, distance) = (i, d);
                }
            }

            if (farthest >= 0)
            {
                keep[farthest] = true;
                stack.Push((range.First, farthest));
                stack.Push((farthest, range.Last));
            }
        }
    }

    /// <summary>Zet extra punten op lange rechte stukken, zodat er nergens een groter gat is dan <paramref name="maxMeters"/>.</summary>
    public static Track Densify(Track track, double maxMeters)
    {
        var result = new List<TrackPoint>();
        foreach (var point in track.Points)
        {
            if (result.Count > 0 && !point.StartsSegment)
            {
                var from = result[^1];
                var steps = (int)Math.Ceiling(Geo.Distance(from, point) / maxMeters);
                for (var i = 1; i < steps; i++)
                {
                    result.Add(new TrackPoint(
                        double.Lerp(from.Latitude, point.Latitude, (double)i / steps),
                        double.Lerp(from.Longitude, point.Longitude, (double)i / steps)));
                }
            }

            result.Add(point);
        }

        return new Track(result);
    }

    private static double DistanceToLine(TrackPoint p, TrackPoint a, TrackPoint b) => ToLine(p, a, b).Meters;

    /// <summary>Het dichtstbijzijnde punt op het lijnstuk, als deel van de lengte, en de afstand ernaartoe.</summary>
    // Op de schaal van een loop is een plat vlak rond het punt nauwkeurig genoeg.
    internal static (double Part, double Meters) ToLine(TrackPoint p, TrackPoint a, TrackPoint b)
    {
        var scale = Math.Cos(double.DegreesToRadians(a.Latitude));
        var (px, py) = ((p.Longitude - a.Longitude) * scale, p.Latitude - a.Latitude);
        var (bx, by) = ((b.Longitude - a.Longitude) * scale, b.Latitude - a.Latitude);
        var length = (bx * bx) + (by * by);
        var t = length == 0 ? 0 : Math.Clamp(((px * bx) + (py * by)) / length, 0, 1);
        return (t, Math.Sqrt(Math.Pow(px - (t * bx), 2) + Math.Pow(py - (t * by), 2)) * MetersPerDegree);
    }
}
