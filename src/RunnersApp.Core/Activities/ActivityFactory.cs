using RunnersApp.Core.Tracks;

namespace RunnersApp.Core.Activities;

public static class ActivityFactory
{
    /// <summary>Zoveel mag een ingevoerde afstand boven een recordafstand liggen om nog mee te tellen.</summary>
    private const double ManualTolerance = 1.02;

    public static Activity FromTrack(
        Track track,
        string title,
        ActivityType type,
        ActivitySource source,
        TimeZoneInfo timeZone)
    {
        if (!track.HasTime)
        {
            throw new ArgumentException("Een activiteit heeft een spoor met tijden nodig.", nameof(track));
        }

        return new Activity
        {
            Id = Guid.CreateVersion7(),
            Title = title,
            StartedAt = TimeZoneInfo.ConvertTime(track.StartedAt!.Value, timeZone),
            DistanceMeters = track.DistanceMeters,
            Duration = track.MovingTime,
            Elapsed = track.Elapsed,
            ElevationGainMeters = track.ElevationGainMeters,
            Type = type,
            Source = source,
            HasTrack = true,
            BestEfforts = track.BestEfforts(),
        };
    }

    public static Activity Manual(
        string title,
        DateTimeOffset startedAt,
        double distanceMeters,
        TimeSpan duration,
        ActivityType type,
        string? notes = null) => new()
        {
            Id = Guid.CreateVersion7(),
            Title = title,
            StartedAt = startedAt,
            DistanceMeters = distanceMeters,
            Duration = duration,
            Type = type,
            Source = ActivitySource.Manual,
            Notes = notes,
            BestEfforts = ManualBestEfforts(distanceMeters, duration),
        };

    /// <summary>
    /// Zonder GPS-spoor is alleen de totaaltijd bekend. Die telt als record voor een afstand die
    /// de loper (vrijwel) precies heeft gelopen; delen van een langere loop worden niet geschat.
    /// </summary>
    public static IReadOnlyList<BestEffort> ManualBestEfforts(double distanceMeters, TimeSpan duration) =>
        duration <= TimeSpan.Zero
            ? []
            : [.. RaceDistance.All
                .Where(d => distanceMeters >= d.Meters && distanceMeters <= d.Meters * ManualTolerance)
                .Select(d => new BestEffort(d.Key, duration))];
}
