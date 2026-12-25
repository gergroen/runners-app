using RunnersApp.Core.Tracks;
using RunnersApp.Core.Workouts;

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

    /// <param name="workout">De training uit het bestand.</param>
    /// <param name="track">Het GPS-spoor, als dat er is: dan komen afstand en tijd daaruit.</param>
    /// <param name="title">Naam van de activiteit.</param>
    /// <param name="timeZone">Tijdzone van de loper.</param>
    public static Activity FromWorkout(Workout workout, Track? track, string title, TimeZoneInfo timeZone)
    {
        var startedAt = TimeZoneInfo.ConvertTime(workout.StartedAt!.Value, timeZone);
        var activity = track is { HasTime: true }
            ? FromTrack(track, title, ActivityType.Easy, ActivitySource.Gpx, timeZone)
            : Manual(title, startedAt, workout.DistanceMeters, workout.Duration, ActivityType.Easy);

        // De start van het horloge, niet die van het spoor: GPS komt soms pas na een paar minuten.
        // Zo herkent de app dezelfde loop ook als hij nog eens wordt aangeboden.
        return activity with
        {
            StartedAt = startedAt,
            Source = ActivitySource.Gpx,
            Elapsed = activity.Elapsed ?? workout.Elapsed,
            HeartRate = workout.HeartRate,
        };
    }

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
