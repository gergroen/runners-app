using RunnersApp.Core.Intervals;

namespace RunnersApp.Core.Activities;

public enum ActivityType
{
    Easy,
    LongRun,
    Interval,
    Race,
    Recovery,
}

public enum ActivitySource
{
    Manual,

    /// <summary>Uit een bestand van een horloge of app (ook FIT en TCX; de naam staat zo in back-ups).</summary>
    Gpx,
    Recorded,
}

/// <summary>Een hardloopactiviteit zonder het GPS-spoor; dat staat apart zodat lijsten snel laden.</summary>
public sealed record Activity
{
    public required Guid Id { get; init; }

    public required string Title { get; init; }

    /// <summary>Starttijd met de tijdzone van de loper; statistieken rekenen met deze lokale datum.</summary>
    public required DateTimeOffset StartedAt { get; init; }

    public required double DistanceMeters { get; init; }

    /// <summary>Beweegtijd: de basis voor het tempo.</summary>
    public required TimeSpan Duration { get; init; }

    /// <summary>Verstreken tijd inclusief pauzes, als die bekend is.</summary>
    public TimeSpan? Elapsed { get; init; }

    public double ElevationGainMeters { get; init; }

    public HeartRate? HeartRate { get; init; }

    public ActivityType Type { get; init; }

    public ActivitySource Source { get; init; }

    public string? Notes { get; init; }

    public bool HasTrack { get; init; }

    public IReadOnlyList<BestEffort> BestEfforts { get; init; } = [];

    /// <summary>Hoe elk blok van het intervalschema ging, als de loper er een liep.</summary>
    public IReadOnlyList<BlockResult>? Blocks { get; init; }

    /// <summary>Op welke schoenen, als de loper dat bijhoudt.</summary>
    public Guid? ShoeId { get; init; }

    public DateOnly Date => DateOnly.FromDateTime(StartedAt.DateTime);

    /// <summary>Tempo per kilometer, of <c>null</c> als afstand of tijd ontbreekt.</summary>
    public TimeSpan? Pace => Paces.PerKilometer(DistanceMeters, Duration);
}

public static class Paces
{
    public static TimeSpan? PerKilometer(double distanceMeters, TimeSpan duration) =>
        distanceMeters >= 1 && duration > TimeSpan.Zero ? duration / (distanceMeters / 1000) : null;
}
