using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Xml.Linq;
using RunnersApp.Core.Activities;
using RunnersApp.Core.Tracks;

namespace RunnersApp.Core.Workouts;

/// <summary>
/// Leest trainingen van een Apple Watch uit "Exporteer alle gezondheidsgegevens" van de iPhone.
/// Dat zip-bestand bevat een export.xml met alles sinds het eerste gebruik, vaak honderden
/// megabytes, en per training met GPS een GPX-bestand in workout-routes.
/// </summary>
internal static class AppleHealth
{
    private const int MaxWorkoutSize = 64 * 1024 * 1024;

    /// <summary>De bestandsnaam hangt af van de taal van de iPhone; de inhoud niet.</summary>
    public static async Task<ZipArchiveEntry?> FindExportAsync(ZipArchive archive, CancellationToken cancellationToken)
    {
        var candidates = archive.Entries
            .Where(e => e.Name.EndsWith(".xml", StringComparison.OrdinalIgnoreCase))
            .OrderByDescending(e => e.Length);
        foreach (var entry in candidates.Take(3))
        {
            var start = new byte[4096];
            await using var stream = await entry.OpenAsync(cancellationToken);
            var read = await stream.ReadAtLeastAsync(start, start.Length, throwOnEndOfStream: false, cancellationToken);
            if (start.AsSpan(0, read).IndexOf("HealthData"u8) >= 0)
            {
                return entry;
            }
        }

        return null;
    }

    public static async IAsyncEnumerable<Workout> ReadAsync(
        ZipArchive archive,
        ZipArchiveEntry export,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var routes = archive.Entries
            .Where(e => e.Name.EndsWith(".gpx", StringComparison.OrdinalIgnoreCase))
            .DistinctBy(e => e.Name)
            .ToDictionary(e => e.Name);

        await using var stream = await export.OpenAsync(cancellationToken);
        await foreach (var xml in FindWorkoutsAsync(stream, cancellationToken))
        {
            if (ToWorkout(SafeXml.Load(xml, "Apple Gezondheid"), routes) is { } workout)
            {
                yield return workout;
            }
        }
    }

    /// <summary>
    /// Zoekt de trainingen als losse stukken tekst. Alles als XML lezen duurt op een telefoon
    /// minuten: op elke training staan duizenden metingen van stappen en hartslag.
    /// </summary>
    internal static async IAsyncEnumerable<string> FindWorkoutsAsync(
        Stream stream,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var buffer = new byte[1024 * 1024];
        var count = 0;
        while (true)
        {
            var read = await stream.ReadAsync(buffer.AsMemory(count), cancellationToken);
            count += read;
            var position = 0;
            while (TryFind(buffer.AsSpan(position, count - position), out var start, out var length))
            {
                yield return Encoding.UTF8.GetString(buffer, position + start, length);
                position += start + length;
            }

            if (read == 0)
            {
                yield break;
            }

            // Bewaar wat een begin kan zijn van een training die in het volgende stuk verdergaat.
            _ = TryFind(buffer.AsSpan(position, count - position), out var keepFrom, out _);
            position += keepFrom;
            buffer.AsSpan(position, count - position).CopyTo(buffer);
            count -= position;
            if (count == buffer.Length)
            {
                if (buffer.Length >= MaxWorkoutSize)
                {
                    throw new ImportException("Deze export van Apple Gezondheid is beschadigd.");
                }

                Array.Resize(ref buffer, buffer.Length * 2);
            }
        }
    }

    /// <param name="data">Het stuk tekst.</param>
    /// <param name="start">Begin van de training, of vanaf waar het volgende stuk nodig is.</param>
    /// <param name="length">Lengte van de training.</param>
    private static bool TryFind(ReadOnlySpan<byte> data, out int start, out int length)
    {
        var opening = "<Workout "u8;
        var closing = "</Workout>"u8;
        length = 0;
        start = data.IndexOf(opening);
        if (start < 0)
        {
            start = Math.Max(0, data.Length - opening.Length + 1);
            return false;
        }

        var element = data[start..];
        var isQuoted = false;
        for (var i = 0; i < element.Length; i++)
        {
            if (element[i] == '"')
            {
                isQuoted = !isQuoted;
            }
            else if (element[i] == '>' && !isQuoted)
            {
                var end = element.IndexOf(closing);
                length = element[i - 1] == '/' ? i + 1 : end < 0 ? 0 : end + closing.Length;
                return length > 0;
            }
        }

        return false;
    }

    private static Workout? ToWorkout(XElement element, Dictionary<string, ZipArchiveEntry> routes)
    {
        if (Time(element, "startDate") is not { } start)
        {
            return null;
        }

        var distance = Statistic(element, "HKQuantityTypeIdentifierDistanceWalkingRunning");
        var heartRate = Statistic(element, "HKQuantityTypeIdentifierHeartRate");
        var path = element.Elements("WorkoutRoute").Elements("FileReference").FirstOrDefault()?.Attribute("path")?.Value;
        var route = path is null ? null : routes.GetValueOrDefault(path[(path.LastIndexOf('/') + 1)..]);
        return new Workout
        {
            Sport = element.Attribute("workoutActivityType")?.Value == "HKWorkoutActivityTypeRunning" ? Sport.Running : Sport.Other,
            StartedAt = start,

            // Tot iOS 15 stond de afstand op de training zelf, daarna bij de statistieken.
            DistanceMeters = distance is null
                ? Meters(Number(element, "totalDistance"), element.Attribute("totalDistanceUnit")?.Value)
                : Meters(Number(distance, "sum"), distance.Attribute("unit")?.Value),
            Duration = Duration(element),
            Elapsed = Time(element, "endDate") - start,
            HeartRate = heartRate is not null && Number(heartRate, "average") is { } average && Number(heartRate, "maximum") is { } max
                ? new HeartRate((int)Math.Round(average), (int)Math.Round(max))
                : null,
            LoadTrackAsync = () => ReadRouteAsync(route),
        };
    }

    private static async Task<Track?> ReadRouteAsync(ZipArchiveEntry? route)
    {
        if (route is null)
        {
            return null;
        }

        try
        {
            await using var stream = await route.OpenAsync();
            using var reader = new StreamReader(stream);
            return Gpx.Read(await reader.ReadToEndAsync()).Track;
        }
        catch (ImportException)
        {
            // Bekende fout van iOS: sommige routebestanden zijn leeg. Afstand en tijd zijn er dan nog wel.
            return null;
        }
    }

    // Alleen directe kinderen: een WorkoutActivity heeft eigen, gedeeltelijke statistieken.
    private static XElement? Statistic(XElement workout, string type) =>
        workout.Elements("WorkoutStatistics").FirstOrDefault(e => e.Attribute("type")?.Value == type);

    private static double Meters(double? value, string? unit) => (value ?? 0) * unit switch
    {
        "mi" => 1609.344,
        "m" => 1,
        "yd" => 0.9144,
        _ => 1000,
    };

    private static TimeSpan Duration(XElement workout) => (Number(workout, "duration") ?? 0) * workout.Attribute("durationUnit")?.Value switch
    {
        "s" or "sec" => TimeSpan.FromSeconds(1),
        "hr" => TimeSpan.FromHours(1),
        _ => TimeSpan.FromMinutes(1),
    };

    private static double? Number(XElement element, string attribute) =>
        double.TryParse(element.Attribute(attribute)?.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var value)
            && double.IsFinite(value) ? value : null;

    private static DateTimeOffset? Time(XElement element, string attribute) =>
        DateTimeOffset.TryParseExact(
            element.Attribute(attribute)?.Value,
            "yyyy-MM-dd HH:mm:ss zzz",
            CultureInfo.InvariantCulture,
            DateTimeStyles.None,
            out var time) ? time : null;
}
