using RunnersApp.Core.Intervals;
using RunnersApp.Core.Tracks;

namespace RunnersApp.Core.Planning;

/// <summary>Een loop die nog moet komen.</summary>
public sealed record PlannedRun
{
    /// <summary>Zonder route of schema is niet bekend hoe lang de loop duurt.</summary>
    public static readonly TimeSpan DefaultDuration = TimeSpan.FromHours(1);

    /// <summary>Zo lang na de start staat hij nog bij wat er komt: misschien ben je nog onderweg.</summary>
    private static readonly TimeSpan Grace = TimeSpan.FromHours(3);

    public required Guid Id { get; init; }

    public required string Name { get; init; }

    public required DateTimeOffset StartsAt { get; init; }

    public Guid? RouteId { get; init; }

    public Guid? PlanId { get; init; }

    /// <summary>Hoe de startplek heet, zoals de loper hem noemt.</summary>
    public string? Place { get; init; }

    /// <summary>Waar de start is, voor het weer en de zon.</summary>
    public double? Latitude { get; init; }

    public double? Longitude { get; init; }

    public TrackPoint? Spot => Latitude is { } latitude && Longitude is { } longitude ? new TrackPoint(latitude, longitude) : null;

    public bool IsValid => Name is not null && (Spot is { } spot ? Geo.IsValid(spot.Latitude, spot.Longitude) : Latitude is null && Longitude is null);

    public bool IsPast(DateTimeOffset now) => now >= StartsAt + Grace;

    /// <summary>Hoe lang de loop ongeveer duurt: het schema, en wat er daarna van de route over is rustig aan.</summary>
    public static TimeSpan Estimate(IntervalPlan? plan, double? routeMeters, PaceGuess paces)
    {
        if (plan is null && routeMeters is not > 0)
        {
            return DefaultDuration;
        }

        var (time, meters) = (TimeSpan.Zero, 0d);
        foreach (var block in plan?.Steps().Select(s => s.Block) ?? [])
        {
            var pace = paces.For(block);
            time += block.Duration ?? (block.Meters!.Value / 1000 * pace);
            meters += block.Meters ?? (block.Duration!.Value / pace * 1000);
        }

        return time + (Math.Max(0, (routeMeters ?? 0) - meters) / 1000 * paces.Easy);
    }
}
