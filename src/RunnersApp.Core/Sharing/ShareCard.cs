using RunnersApp.Core.Activities;
using RunnersApp.Core.Formatting;
using RunnersApp.Core.Planning;
using RunnersApp.Core.Tracks;

namespace RunnersApp.Core.Sharing;

public sealed record ShareFact(string Label, string Value);

/// <summary>Wat de ontvanger te zien krijgt: bewust alleen de getoonde tekst, geen ruwe gegevens.</summary>
public sealed record ShareCard
{
    public const string WeatherLabel = "Weer";
    private const string PlannedRunKind = "Geplande loop";

    public required string Kind { get; init; }

    /// <summary>Een loop die nog moet komen heeft hele zinnen in plaats van korte cijfers.</summary>
    public bool IsPlannedRun => Kind == PlannedRunKind;

    public required string Title { get; init; }

    public string? Subtitle { get; init; }

    public IReadOnlyList<ShareFact> Facts { get; init; } = [];

    /// <summary>De lijn van de route (<see cref="TrackCodec"/>), alleen als de loper daarvoor kiest.</summary>
    public string? Route { get; init; }

    public string ToText()
    {
        var facts = string.Join(IsPlannedRun ? "\n" : " · ", Facts.Select(f => $"{f.Label}: {f.Value}"));
        return Subtitle is null ? $"{Title}\n{facts}" : $"{Title} ({Subtitle})\n{facts}";
    }

    public static ShareCard ForActivity(Activity activity, Track? route)
    {
        List<ShareFact> facts =
        [
            new("Afstand", Dutch.Kilometers(activity.DistanceMeters)),
            new("Tijd", Dutch.Duration(activity.Duration)),
            new("Tempo", Dutch.Pace(activity.Pace)),
        ];
        if (activity.ElevationGainMeters >= 1)
        {
            facts.Add(new("Hoogtemeters", Dutch.Meters(activity.ElevationGainMeters)));
        }

        return new ShareCard
        {
            Kind = "Activiteit",
            Title = activity.Title,
            Subtitle = Dutch.Date(activity.Date),
            Facts = facts,
            Route = route is null ? null : EncodeRoute(route),
        };
    }

    /// <summary>Een route om na te lopen: de hele lijn gaat mee, ook start en finish.</summary>
    public static ShareCard ForRoute(string name, Track route)
    {
        List<ShareFact> facts = [new("Afstand", Dutch.Kilometers(route.DistanceMeters))];
        if (route.ElevationGainMeters >= 1)
        {
            facts.Add(new("Hoogtemeters", Dutch.Meters(route.ElevationGainMeters)));
        }

        return new ShareCard { Kind = "Route", Title = name, Facts = facts, Route = EncodePlanned(route) };
    }

    /// <summary>Een loop die nog moet komen, om anderen voor uit te nodigen. Wat de app niet weet, blijft weg.</summary>
    public static ShareCard ForPlannedRun(RunBriefing briefing)
    {
        var (run, plan) = (briefing.Run, briefing.Plan);
        var weather = briefing.Weather is null ? null
            : briefing.WeatherFrom is { } from ? $"{briefing.Weather.Describe()} (verwachting van {Dutch.DayMonth(DateOnly.FromDateTime(from.DateTime))}, Open-Meteo.com)"
            : briefing.Weather.Describe();
        IEnumerable<(string Label, string? Value)> facts =
        [
            ("Start", run.Place),
            ("Route", briefing.Route is { } route ? $"{briefing.RouteName ?? run.Name}, {Dutch.Kilometers(route.DistanceMeters)}" : null),
            ("Schema", plan is null ? null : $"{plan.Name}: {plan.Describe()}"),
            (WeatherLabel, weather),
            ("Verlichting", briefing.Light?.Summary),
            ("Kleding", briefing.Clothing?.Summary),
        ];
        return new ShareCard
        {
            Kind = PlannedRunKind,
            Title = run.Name,
            Subtitle = Dutch.DateTime(run.StartsAt),
            Facts = [.. facts.Where(f => !string.IsNullOrWhiteSpace(f.Value)).Select(f => new ShareFact(f.Label, f.Value!))],
            Route = briefing.Route is null ? null : EncodePlanned(briefing.Route),
        };
    }

    public static ShareCard ForRecord(PersonalRecord record) => new()
    {
        Kind = "Persoonlijk record",
        Title = record.Distance.Name,
        Subtitle = Dutch.Date(record.Activity.Date),
        Facts =
        [
            new("Tijd", Dutch.Duration(record.Duration)),
            new("Tempo", Dutch.Pace(record.Pace)),
        ],
    };

    public static ShareCard ForPeriod(string title, PeriodTotal total) => new()
    {
        Kind = "Statistieken",
        Title = title,
        Facts =
        [
            new("Afstand", Dutch.Kilometers(total.DistanceMeters, 1)),
            new("Activiteiten", Dutch.Number(total.Count)),
            new("Tijd", Dutch.Duration(total.Duration)),
            new("Tempo", Dutch.Pace(total.Pace)),
        ],
    };

    /// <summary>Een route om te lopen: helemaal, maar zonder tijden en hoogtes.</summary>
    public static string EncodePlanned(Track route) => EncodeLine(route, 2, MaxPlannedPoints);

    /// <summary>Zonder tijden en hoogtes, en zonder de omgeving van start en finish.</summary>
    private static string? EncodeRoute(Track track)
    {
        var visible = TrackEditing.HideEnds(track, HiddenRadiusMeters);
        return visible.Points.Count < 2 ? null : EncodeLine(visible, 5, MaxRoutePoints);
    }

    private static string EncodeLine(Track track, double tolerance, int maxPoints)
    {
        var simplified = TrackEditing.Simplify(track, tolerance);
        while (simplified.Points.Count > maxPoints)
        {
            tolerance *= 1.5;
            var next = TrackEditing.Simplify(track, tolerance);
            if (next.Points.Count == simplified.Points.Count && tolerance > 1000)
            {
                break;
            }

            simplified = next;
        }

        return TrackCodec.Encode(simplified, locationOnly: true);
    }

    public const double HiddenRadiusMeters = 200;
    private const int MaxRoutePoints = 250;
    private const int MaxPlannedPoints = 600;
}
