using System.Text.Json;
using System.Text.Json.Serialization;
using RunnersApp.Core.Activities;
using RunnersApp.Core.Intervals;
using RunnersApp.Core.Planning;
using RunnersApp.Core.Routes;
using RunnersApp.Core.Sharing;
using RunnersApp.Core.Tracks;

namespace RunnersApp.Core.Storage;

public sealed record AppSettings
{
    /// <summary>Kaart, paden, hoogtes en plaatsen van PDOK. Staat uit: PDOK ziet anders welk gebied je bekijkt.</summary>
    public bool ShowMapTiles { get; init; }

    /// <summary>Het weer van Open-Meteo. Staat uit: die dienst ziet anders ongeveer waar je start.</summary>
    public bool ShowWeather { get; init; }

    /// <summary>Zelf gekozen tempo's voor blokken zonder doeltempo; <c>null</c> is de standaard.</summary>
    public PaceGuess? Paces { get; init; }

    /// <summary>Hoe ver de loper elke week wil lopen.</summary>
    public double? WeekGoalMeters { get; init; }

    // Deze twee staan standaard aan. Ze heten omgekeerd, zodat instellingen van een oudere app hetzelfde betekenen.

    /// <summary>De stem zegt niets bij elke kilometer.</summary>
    public bool MuteKilometers { get; init; }

    /// <summary>De klok loopt door als de loper stilstaat.</summary>
    public bool KeepClockRunning { get; init; }

    /// <summary>Wanneer de loper voor het laatst een back-up maakte.</summary>
    public DateTimeOffset? BackedUpAt { get; init; }

    /// <summary>Hoeveel loopjes daarin zaten.</summary>
    public int BackedUpRuns { get; init; }

    /// <summary>Wanneer de app voor het laatst om een back-up vroeg of er een maakte.</summary>
    public DateTimeOffset? BackupAskedAt { get; init; }
}

/// <param name="Track">Het spoor tot nu toe; leeg als er alleen een schema loopt.</param>
/// <param name="Active">Looptijd zonder pauzes.</param>
/// <param name="SavedAt">Moment van bewaren.</param>
/// <param name="Intervals">Het schema dat meeloopt.</param>
/// <param name="ScheduleOnly">Alleen het schema met fluitje, zonder GPS en zonder activiteit na afloop.</param>
/// <param name="ScreenOff">Het fluitje speelt als een doorlopend geluid, zodat het scherm op slot mag.</param>
/// <param name="RouteId">De route die de loper volgt.</param>
/// <param name="Group">De groep waarmee de loper loopt.</param>
/// <param name="PlannedRunId">De geplande loop die de loper loopt.</param>
/// <param name="GoalMeters">Hoe ver de loper wil lopen.</param>
public sealed record RecordingDraft(
    string Track,
    TimeSpan Active,
    DateTimeOffset SavedAt,
    IntervalState? Intervals = null,
    bool ScheduleOnly = false,
    bool ScreenOff = false,
    Guid? RouteId = null,
    GroupRun? Group = null,
    Guid? PlannedRunId = null,
    double? GoalMeters = null);

public sealed record Backup
{
    /// <summary>
    /// Versie 2 kent intervalschema's met blokgroepen, versie 3 de hartslag in een spoor. Wat er verder bij kwam,
    /// slaat een oudere app gewoon over.
    /// </summary>
    public const int CurrentVersion = 3;

    public int Version { get; init; } = CurrentVersion;

    public required DateTimeOffset ExportedAt { get; init; }

    public IReadOnlyList<Activity> Activities { get; init; } = [];

    public IReadOnlyList<SavedRoute> Routes { get; init; } = [];

    public IReadOnlyList<IntervalPlan> Plans { get; init; } = [];

    /// <summary>Geplande lopen. Ontbreken in een back-up van een oudere app.</summary>
    public IReadOnlyList<PlannedRun> PlannedRuns { get; init; } = [];

    /// <summary>Schoenen. Ontbreken in een back-up van een oudere app.</summary>
    public IReadOnlyList<Shoe> Shoes { get; init; } = [];

    /// <summary>GPS-sporen (<see cref="TrackCodec"/>) per activiteit of route.</summary>
    public IReadOnlyDictionary<Guid, string> Tracks { get; init; } = new Dictionary<Guid, string>();

    public string ToJson() => JsonSerializer.Serialize(this, RunnersJsonContext.Default.Backup);

    /// <exception cref="FormatException">Het bestand is geen bruikbare back-up; de melding is voor de gebruiker.</exception>
    public static Backup Parse(string json)
    {
        Backup? backup;
        try
        {
            backup = JsonSerializer.Deserialize(json, RunnersJsonContext.Default.Backup);
        }
        catch (JsonException e)
        {
            throw new FormatException("Dit is geen back-up van Runners App.", e);
        }

        if (backup is null || backup.Version < 1)
        {
            throw new FormatException("Dit is geen back-up van Runners App.");
        }

        if (backup.Version > CurrentVersion)
        {
            throw new FormatException("Deze back-up komt uit een nieuwere versie van de app. Werk de app eerst bij.");
        }

        // Alles of niets: een beschadigd spoor moet blijken voordat er iets wordt opgeslagen.
        foreach (var track in backup.Tracks.Values)
        {
            _ = TrackCodec.Decode(track);
        }

        foreach (var stop in backup.Routes.SelectMany(r => r.Drawing ?? []))
        {
            _ = stop.ToStop();
        }

        if (!backup.Plans.All(p => p.IsValid))
        {
            throw new FormatException("In deze back-up staat een beschadigd intervalschema.");
        }

        if (!backup.PlannedRuns.All(r => r is { IsValid: true }))
        {
            throw new FormatException("In deze back-up staat een beschadigde geplande loop.");
        }

        if (!backup.Shoes.All(s => s is { IsValid: true }))
        {
            throw new FormatException("In deze back-up staat een beschadigd paar schoenen.");
        }

        if (!backup.Activities.All(a => a.Blocks?.All(b => b is { IsValid: true }) ?? true))
        {
            throw new FormatException("In deze back-up staat een loop met beschadigde blokken.");
        }

        return backup;
    }
}

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    IgnoreReadOnlyProperties = true,
    UseStringEnumConverter = true)]
[JsonSerializable(typeof(Activity))]
[JsonSerializable(typeof(SavedRoute))]
[JsonSerializable(typeof(AppSettings))]
[JsonSerializable(typeof(RecordingDraft))]
[JsonSerializable(typeof(IntervalPlan[]))]
[JsonSerializable(typeof(OfflineArea[]))]
[JsonSerializable(typeof(Activity[]))]
[JsonSerializable(typeof(SavedRoute[]))]
[JsonSerializable(typeof(PlannedRun[]))]
[JsonSerializable(typeof(Shoe[]))]
[JsonSerializable(typeof(Backup))]
[JsonSerializable(typeof(ShareCard))]
[JsonSerializable(typeof(GroupRun))]
public sealed partial class RunnersJsonContext : JsonSerializerContext;
