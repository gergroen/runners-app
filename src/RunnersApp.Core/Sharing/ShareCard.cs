using RunnersApp.Core.Activities;
using RunnersApp.Core.Formatting;
using RunnersApp.Core.Tracks;

namespace RunnersApp.Core.Sharing;

public sealed record ShareFact(string Label, string Value);

/// <summary>Wat de ontvanger te zien krijgt: bewust alleen de getoonde tekst, geen ruwe gegevens.</summary>
public sealed record ShareCard
{
    public required string Kind { get; init; }

    public required string Title { get; init; }

    public string? Subtitle { get; init; }

    public IReadOnlyList<ShareFact> Facts { get; init; } = [];

    /// <summary>De lijn van de route (<see cref="TrackCodec"/>), alleen als de loper daarvoor kiest.</summary>
    public string? Route { get; init; }

    public string ToText()
    {
        var facts = string.Join(" · ", Facts.Select(f => $"{f.Label}: {f.Value}"));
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

    /// <summary>Zonder tijden en hoogtes, en zonder de omgeving van start en finish.</summary>
    private static string? EncodeRoute(Track track)
    {
        var visible = TrackEditing.HideEnds(track, HiddenRadiusMeters);
        if (visible.Points.Count < 2)
        {
            return null;
        }

        var tolerance = 5d;
        var simplified = TrackEditing.Simplify(visible, tolerance);
        while (simplified.Points.Count > MaxRoutePoints)
        {
            tolerance *= 1.5;
            var next = TrackEditing.Simplify(visible, tolerance);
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
}
