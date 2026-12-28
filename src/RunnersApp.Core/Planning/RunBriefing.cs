using RunnersApp.Core.Intervals;
using RunnersApp.Core.Routes;
using RunnersApp.Core.Tracks;
using RunnersApp.Core.Weather;

namespace RunnersApp.Core.Planning;

/// <summary>Een geplande loop met alles wat de app erbij weet: de route, het schema, het weer en het advies.</summary>
public sealed record RunBriefing
{
    public required PlannedRun Run { get; init; }

    /// <summary>Wanneer de loop ongeveer klaar is.</summary>
    public required DateTimeOffset EndsAt { get; init; }

    /// <summary>Of het eind een schatting is met de route of het schema, en niet zomaar een uur.</summary>
    public bool HasEstimate { get; init; }

    public string? RouteName { get; init; }

    public Track? Route { get; init; }

    public IntervalPlan? Plan { get; init; }

    /// <summary>Waar de loop begint, of <c>null</c> als de app dat niet weet.</summary>
    public TrackPoint? Spot { get; init; }

    public RunWeather? Weather { get; init; }

    /// <summary>Van wanneer de verwachting is.</summary>
    public DateTimeOffset? WeatherFrom { get; init; }

    public LightAdvice? Light { get; init; }

    public ClothingAdvice? Clothing { get; init; }

    public static RunBriefing Create(
        PlannedRun run,
        SavedRoute? route,
        Track? track,
        IntervalPlan? plan,
        PaceGuess paces,
        LongForecast? forecast = null,
        DateTimeOffset? fetchedAt = null)
    {
        // Is de route intussen aangepast, dan telt waar hij nu begint.
        var line = track is { Points.Count: > 1 } ? track : null;
        var spot = line?.Points[0] ?? run.Spot;
        var endsAt = run.StartsAt + PlannedRun.Estimate(plan, line?.DistanceMeters ?? run.Meters, paces);
        var weather = spot is null ? null : forecast?.During(run.StartsAt, endsAt);
        return new RunBriefing
        {
            Run = run,
            EndsAt = endsAt,
            HasEstimate = plan is not null || line is not null || run.Meters is not null,
            RouteName = line is null ? null : route?.Name,
            Route = line,
            Plan = plan,
            Spot = spot,
            Weather = weather,
            WeatherFrom = weather is null ? null : fetchedAt?.ToOffset(run.StartsAt.Offset),
            Light = spot is { } place ? LightAdvice.For(place, run.StartsAt, endsAt, weather is { IsFoggy: true }) : null,
            Clothing = weather is null ? null : ClothingAdvice.For(weather),
        };
    }
}
