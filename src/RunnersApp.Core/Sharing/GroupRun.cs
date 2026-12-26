using RunnersApp.Core.Intervals;
using RunnersApp.Core.Tracks;

namespace RunnersApp.Core.Sharing;

/// <summary>
/// Een loop om samen te doen. Er is geen server: elke telefoon weet uit het schema en het moment van
/// starten zelf in welk blok de groep zit. Daarom kan niemand pauzeren of een blok overslaan.
/// </summary>
public sealed record GroupRun
{
    /// <summary>Het moment waarop het schema begon.</summary>
    public required DateTimeOffset StartedAt { get; init; }

    public required IntervalPlan Plan { get; init; }

    public string? RouteName { get; init; }

    /// <summary>De hele lijn van de route (<see cref="TrackCodec"/>), als de starter er een volgt.</summary>
    public string? Route { get; init; }

    /// <summary>Een blok op afstand duurt voor iedereen anders lang; daar valt niet samen op te fluiten.</summary>
    public static bool Supports(IntervalPlan plan) => plan.TotalTime is not null;

    public static GroupRun Create(DateTimeOffset startedAt, IntervalPlan plan, string? routeName, Track? route) => new()
    {
        StartedAt = startedAt.ToUniversalTime(),
        // Het nummer van het schema zegt alleen iets op het eigen apparaat.
        Plan = plan with { Id = Guid.Empty },
        RouteName = route is null ? null : routeName,
        Route = route is null ? null : ShareCard.EncodePlanned(route),
    };

    public bool IsOver(DateTimeOffset now) => now - StartedAt >= Plan.TotalTime;

    /// <summary>
    /// Zet de starttijd uit een link om naar de klok van dit apparaat. Een start in de toekomst kan niet:
    /// dan klopt een van de klokken niet, en is nu het beste wat er is.
    /// </summary>
    /// <param name="behind">Hoeveel de klok van dit apparaat achterloopt, zie <see cref="ClockComparison"/>.</param>
    /// <param name="now">De tijd op dit apparaat.</param>
    public GroupRun ToLocalClock(TimeSpan behind, DateTimeOffset now)
    {
        var start = StartedAt - behind;
        return this with { StartedAt = start > now ? now : start };
    }
}
