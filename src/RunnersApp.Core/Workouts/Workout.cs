using RunnersApp.Core.Activities;
using RunnersApp.Core.Tracks;

namespace RunnersApp.Core.Workouts;

public enum Sport
{
    /// <summary>Het bestand noemt geen sport.</summary>
    Unknown,
    Running,
    Other,
}

/// <summary>Een training of route uit een bestand, nog niet bewaard.</summary>
public sealed record Workout
{
    public string? Name { get; init; }

    public Sport Sport { get; init; }

    /// <summary><c>null</c> bij een geplande route: die is nog niet gelopen.</summary>
    public DateTimeOffset? StartedAt { get; init; }

    public double DistanceMeters { get; init; }

    public TimeSpan Duration { get; init; }

    public TimeSpan? Elapsed { get; init; }

    public HeartRate? HeartRate { get; init; }

    /// <summary>
    /// Haalt het GPS-spoor op, of <c>null</c> als dat er niet is (loopband). Pas bij het bewaren
    /// nodig: jaren aan trainingen passen niet tegelijk in het geheugen van een telefoon.
    /// </summary>
    public Func<Task<Track?>> LoadTrackAsync { get; init; } = () => Task.FromResult<Track?>(null);

    public static Workout FromTrack(Track track, string? name, Sport sport, HeartRate? heartRate) => new()
    {
        Name = name,
        Sport = sport,
        StartedAt = track.StartedAt,
        DistanceMeters = track.DistanceMeters,
        Duration = track.MovingTime,
        Elapsed = track.Elapsed,
        HeartRate = heartRate,
        LoadTrackAsync = () => Task.FromResult<Track?>(track),
    };
}

internal static class Sports
{
    private static readonly string[] NotRunning =
        ["cycl", "bik", "ride", "walk", "hik", "swim", "row", "ski", "skat", "fiets", "wandel", "zwem", "schaats"];

    /// <summary>GPX kent geen vaste namen voor sporten; alleen wat duidelijk iets anders is valt af.</summary>
    public static Sport FromText(string? text) =>
        text is null ? Sport.Unknown
        : text.Contains("run", StringComparison.OrdinalIgnoreCase) || text.Contains("hardlo", StringComparison.OrdinalIgnoreCase) ? Sport.Running
        : NotRunning.Any(s => text.Contains(s, StringComparison.OrdinalIgnoreCase)) ? Sport.Other
        : Sport.Unknown;
}
