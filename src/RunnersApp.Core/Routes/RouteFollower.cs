using RunnersApp.Core.Tracks;

namespace RunnersApp.Core.Routes;

/// <summary>Houdt bij hoe ver je op een route bent en of je er nog op zit.</summary>
public sealed class RouteFollower(Track route)
{
    /// <summary>Verder dan dit van de lijn is geen GPS-ruis meer.</summary>
    public const double OffRouteMeters = 40;

    // Een route kruist zichzelf of gaat dezelfde weg terug. Kijk daarom eerst vlak voor je uit.
    private const double LookBackMeters = 60;
    private const double LookAheadMeters = 400;

    public Track Route => route;

    public double AlongMeters { get; private set; }

    /// <summary>Afstand tot de route; <c>null</c> zolang er geen positie is.</summary>
    public double? OffsetMeters { get; private set; }

    public bool IsOffRoute => OffsetMeters > OffRouteMeters;

    public double LeftMeters => Math.Max(0, route.DistanceMeters - AlongMeters);

    public void Update(TrackPoint position)
    {
        if (route.Points.Count < 2)
        {
            return;
        }

        var near = Nearest(position, AlongMeters - LookBackMeters, AlongMeters + LookAheadMeters);
        var best = near.Offset <= OffRouteMeters ? near : Nearest(position, 0, double.MaxValue);

        // Naast de route blijft de voortgang staan: het dichtstbijzijnde punt kan een heel ander deel zijn.
        OffsetMeters = best.Offset;
        if (best.Offset <= OffRouteMeters)
        {
            AlongMeters = best.Along;
        }
    }

    private (double Along, double Offset) Nearest(TrackPoint position, double from, double to)
    {
        var best = (Along: 0d, Offset: double.MaxValue);
        var along = 0d;
        for (var i = 1; i < route.Points.Count && along <= to; i++)
        {
            var (start, end) = (route.Points[i - 1], route.Points[i]);
            if (end.StartsSegment)
            {
                continue;
            }

            var length = Geo.Distance(start, end);
            if (along + length >= from)
            {
                var (part, meters) = TrackEditing.ToLine(position, start, end);
                if (meters < best.Offset)
                {
                    best = (along + (part * length), meters);
                }
            }

            along += length;
        }

        return best;
    }
}
