using RunnersApp.Core.Intervals;
using RunnersApp.Core.Tracks;

namespace RunnersApp.Core.Planning;

/// <summary>Waar een loop in een trainingsplan zat. De app maakt die plannen niet meer, maar ingeplande lopen kunnen er nog uit komen.</summary>
/// <param name="Id">Hetzelfde voor alle lopen die samen zijn ingepland.</param>
/// <param name="Key">Welk plan het was.</param>
/// <param name="Week">De week, vanaf 1.</param>
public sealed record TrainingStep(Guid Id, string Key, int Week);

/// <summary>Een loop die nog moet komen.</summary>
public sealed record PlannedRun
{
    /// <summary>Zonder route of schema is niet bekend hoe lang de loop duurt.</summary>
    public static readonly TimeSpan DefaultDuration = TimeSpan.FromHours(1);

    /// <summary>Zo lang na de start staat hij nog bij wat er komt: misschien ben je nog onderweg.</summary>
    private static readonly TimeSpan Grace = TimeSpan.FromHours(3);

    /// <summary>Wie eerder of later vertrok, liep nog steeds deze loop.</summary>
    private static readonly TimeSpan MaxShift = TimeSpan.FromHours(3);

    public required Guid Id { get; init; }

    public required string Name { get; init; }

    public required DateTimeOffset StartsAt { get; init; }

    public Guid? RouteId { get; init; }

    /// <summary>Een bewaard intervalschema.</summary>
    public Guid? PlanId { get; init; }

    /// <summary>Een schema dat alleen bij deze loop hoort, zoals bij een loop uit een oud trainingsplan.</summary>
    public IntervalPlan? Plan { get; init; }

    /// <summary>Hoe ver de loper wil lopen, bij een loop zonder route.</summary>
    public double? Meters { get; init; }

    /// <summary>Hoe deze loop bedoeld is.</summary>
    public string? Advice { get; init; }

    /// <summary>Het oude trainingsplan waar deze loop uit komt.</summary>
    public TrainingStep? Training { get; init; }

    /// <summary>De activiteit die ervan kwam: dan is deze loop gelopen.</summary>
    public Guid? ActivityId { get; init; }

    /// <summary>Hoe de startplek heet, zoals de loper hem noemt.</summary>
    public string? Place { get; init; }

    /// <summary>Waar de start is, voor het weer en de zon.</summary>
    public double? Latitude { get; init; }

    public double? Longitude { get; init; }

    public TrackPoint? Spot => Latitude is { } latitude && Longitude is { } longitude ? new TrackPoint(latitude, longitude) : null;

    public bool IsValid =>
        Name is not null
        && (Spot is { } spot ? Geo.IsValid(spot.Latitude, spot.Longitude) : Latitude is null && Longitude is null)
        && Plan is null or { IsValid: true }
        && Meters is null or (> 0 and < 1_000_000);

    public bool IsDone => ActivityId is not null;

    /// <summary>Gelopen, of het moment is voorbij.</summary>
    public bool IsPast(DateTimeOffset now) => IsDone || now >= StartsAt + Grace;

    /// <summary>Het schema van deze loop: dat van hemzelf, of een bewaard schema.</summary>
    public IntervalPlan? FindPlan(IEnumerable<IntervalPlan> saved) => Plan ?? saved.FirstOrDefault(p => p.Id == PlanId);

    /// <summary>De geplande loop die bij een activiteit past: het dichtst bij de tijd waarop de loper vertrok, en nog niet gelopen.</summary>
    public static PlannedRun? Match(IEnumerable<PlannedRun> runs, DateTimeOffset startedAt) => runs
        .Where(r => !r.IsDone && (r.StartsAt - startedAt).Duration() <= MaxShift)
        .MinBy(r => (r.StartsAt - startedAt).Duration());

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
