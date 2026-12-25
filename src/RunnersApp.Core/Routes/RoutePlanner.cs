using RunnersApp.Core.Tracks;

namespace RunnersApp.Core.Routes;

/// <summary>Rekent de lijnen uit die in een getekende route nog ontbreken.</summary>
public sealed class RoutePlanner(PathNetwork network)
{
    /// <summary>Lukt een stuk over de paden niet, dan wordt het een rechte lijn met een <see cref="LegProblem"/>.</summary>
    public async Task<RoutePlan> CompleteAsync(RoutePlan plan)
    {
        if (plan.Stops is [{ Leg: LegKind.Paths } only])
        {
            // Meteen op de weg zetten: dan zie je waar de route echt begint.
            return (await TrySnapAsync(only.Position)).Point is { OffsetMeters: > 0.1 } start
                ? RoutePlan.Of([only with { Position = start.Position }])
                : plan;
        }

        if (plan.IsComplete)
        {
            return plan;
        }

        RouteStop[] stops = [.. plan.Stops];

        for (var i = 1; i < stops.Length; i++)
        {
            if (stops[i].Line.Count == 0)
            {
                await CompleteLegAsync(stops, i);
            }
        }

        return RoutePlan.Of(stops);
    }

    private async Task CompleteLegAsync(RouteStop[] stops, int index)
    {
        var (previous, stop) = (stops[index - 1], stops[index]);
        if (stop.Leg != LegKind.Paths)
        {
            stops[index] = stop with { Line = [previous.Position, stop.Position] };
            return;
        }

        var (start, startProblem) = await TrySnapAsync(previous.Position);
        var (end, endProblem) = await TrySnapAsync(stop.Position);
        IReadOnlyList<TrackPoint>? line = null;
        var problem = startProblem == LegProblem.None ? endProblem : startProblem;
        if (start is not null && end is not null)
        {
            (line, problem) = await TryFindAsync(start, end);
        }

        if (line is null)
        {
            stops[index] = stop with { Line = [previous.Position, stop.Position], Problem = problem };
            return;
        }

        // Een los punt schuift naar het pad. Ligt er al een lijn aan vast, dan blijft het staan en komt er een stukje bij.
        if (index == 1 && previous.Leg == LegKind.Paths)
        {
            previous = previous with { Position = start!.Position };
            stops[0] = previous;
        }

        if (index == stops.Length - 1 || stops[index + 1].Line.Count == 0)
        {
            stop = stop with { Position = end!.Position };
        }

        stops[index] = stop with { Line = [previous.Position, .. line, stop.Position] };
    }

    private async Task<(PathPoint? Point, LegProblem Problem)> TrySnapAsync(TrackPoint point)
    {
        try
        {
            return await network.SnapAsync(point) is { } snapped ? (snapped, LegProblem.None) : (null, LegProblem.NoPath);
        }
        catch (MapServiceException)
        {
            return (null, LegProblem.Unavailable);
        }
    }

    private async Task<(IReadOnlyList<TrackPoint>? Line, LegProblem Problem)> TryFindAsync(PathPoint from, PathPoint to)
    {
        try
        {
            return await network.FindAsync(from, to) is { } line ? (line, LegProblem.None) : (null, LegProblem.NoPath);
        }
        catch (MapServiceException)
        {
            return (null, LegProblem.Unavailable);
        }
    }
}
