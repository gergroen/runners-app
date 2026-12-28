using RunnersApp.Core.Tracks;

namespace RunnersApp.Core.Routes;

/// <summary>
/// Bedenkt een rondje van een gevraagde lengte: een cirkel door de start, waarvan een paar punten over de paden met
/// elkaar verbonden worden. Een weg is nooit een cirkel, dus daarna wordt de cirkel groter of kleiner tot de lengte klopt.
/// </summary>
public static class LoopRoute
{
    public const double MinMeters = 2_000;
    public const double MaxMeters = 30_000;

    /// <summary>Zo dichtbij is goed genoeg.</summary>
    private const double Tolerance = 0.04;

    /// <summary>Verder ernaast is geen antwoord op de vraag.</summary>
    private const double MaxOff = 0.2;

    private const int MaxTries = 5;

    /// <summary>Ligt er water of een snelweg in de weg, dan eerst de andere kant op en daarna opzij.</summary>
    private static readonly double[] Turns = [0, 180, 90, 270];

    /// <summary>Een weg slingert: zoveel langer is hij dan de cirkel waar hij langs loopt.</summary>
    private const double UsualDetour = 1.3;

    private const double MetersPerDegree = 111_195;

    /// <param name="planner">Zoekt de weg tussen twee punten.</param>
    /// <param name="start">Waar het rondje begint en eindigt.</param>
    /// <param name="meters">De gevraagde lengte.</param>
    /// <param name="variant">Een ander getal geeft een rondje een andere kant op.</param>
    /// <returns>Het rondje, of <c>null</c> als er hier geen te maken is.</returns>
    /// <exception cref="MapServiceException">De paden zijn niet op te halen.</exception>
    public static async Task<RoutePlan?> SuggestAsync(RoutePlanner planner, TrackPoint start, double meters, int variant)
    {
        // De gulden hoek: elke volgende variant ligt ver van alle vorige.
        var bearing = variant * 137.508 % 360;
        foreach (var turn in Turns)
        {
            if (await TryAsync(planner, start, meters, bearing + turn) is { } plan)
            {
                return plan;
            }
        }

        return null;
    }

    private static async Task<RoutePlan?> TryAsync(RoutePlanner planner, TrackPoint start, double meters, double bearing)
    {
        var radius = meters / UsualDetour / Math.Tau;
        (RoutePlan Plan, double Off)? best = null;
        for (var attempt = 0; attempt < MaxTries; attempt++)
        {
            var plan = await planner.CompleteAsync(Circle(start, radius, bearing, corners: meters > 15_000 ? 5 : 3));
            if (plan.Stops.Any(s => s.Problem == LegProblem.Unavailable))
            {
                throw new MapServiceException("De paden zijn nu niet op te halen. Kijk of je internet hebt en probeer het nog eens.");
            }

            plan = CutDeadEnds(plan);
            var length = plan.Track.DistanceMeters;
            if (plan.Stops.Any(s => s.Problem != LegProblem.None) || length < 1)
            {
                break;
            }

            var off = Math.Abs(length - meters) / meters;
            if (best is null || off < best.Value.Off)
            {
                best = (plan, off);
            }

            if (off <= Tolerance)
            {
                break;
            }

            radius *= Math.Clamp(meters / length, 0.6, 1.6);
        }

        return best is { Off: <= MaxOff } found ? found.Plan : null;
    }

    private static RoutePlan Circle(TrackPoint start, double radius, double bearing, int corners)
    {
        var plan = RoutePlan.Empty.Add(start, LegKind.Paths);
        var center = Move(start, radius, bearing);
        for (var i = 1; i <= corners; i++)
        {
            plan = plan.Add(Move(center, radius, bearing + 180 + (360d * i / (corners + 1))), LegKind.Paths);
        }

        return plan.BackToStart(LegKind.Paths);
    }

    /// <summary>
    /// Een punt van de cirkel valt soms in een doodlopende straat. Het stukje heen en terug heeft geen zin: het punt
    /// schuift naar de plek waar de wegen uit elkaar gaan.
    /// </summary>
    private static RoutePlan CutDeadEnds(RoutePlan plan)
    {
        RouteStop[] stops = [.. plan.Stops];
        for (var i = 1; i < stops.Length - 1; i++)
        {
            List<TrackPoint> into = [.. stops[i].Line];
            List<TrackPoint> onward = [.. stops[i + 1].Line];
            while (into.Count > 2 && onward.Count > 2 && Geo.Distance(into[^2], onward[1]) < 0.5)
            {
                into.RemoveAt(into.Count - 1);
                onward.RemoveAt(0);
            }

            stops[i] = stops[i] with { Position = into[^1], Line = into };
            stops[i + 1] = stops[i + 1] with { Line = onward };
        }

        return RoutePlan.Of(stops);
    }

    private static TrackPoint Move(TrackPoint from, double meters, double bearing)
    {
        var angle = double.DegreesToRadians(bearing);
        return new TrackPoint(
            from.Latitude + (meters * Math.Cos(angle) / MetersPerDegree),
            from.Longitude + (meters * Math.Sin(angle) / (MetersPerDegree * Math.Cos(double.DegreesToRadians(from.Latitude)))));
    }
}
