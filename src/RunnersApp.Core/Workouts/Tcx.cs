using System.Globalization;
using System.Xml.Linq;
using RunnersApp.Core.Activities;
using RunnersApp.Core.Tracks;

namespace RunnersApp.Core.Workouts;

/// <summary>Leest trainingen uit TCX, het oudere formaat van Garmin dat veel apps nog exporteren.</summary>
public static class Tcx
{
    /// <exception cref="ImportException">Het bestand is geen bruikbare TCX; de melding is voor de gebruiker.</exception>
    public static IReadOnlyList<Workout> Read(string xml) => Read(SafeXml.Load(xml, "TCX"));

    internal static IReadOnlyList<Workout> Read(XElement root) =>
        root.Name.LocalName == "TrainingCenterDatabase"
            ? [.. root.Descendants().Where(e => e.Name.LocalName == "Activity").SelectMany(ReadActivity)]
            : throw new ImportException("Dit is geen TCX-bestand.");

    private static IEnumerable<Workout> ReadActivity(XElement activity)
    {
        List<XElement> laps = [.. Elements(activity, "Lap")];
        var points = new List<TrackPoint>();
        var beats = new List<double>();
        foreach (var lap in laps)
        {
            // Een ronde loopt gewoon door; pas een tweede spoor binnen dezelfde ronde volgt op een pauze.
            var isFirst = true;
            foreach (var track in Elements(lap, "Track"))
            {
                var startsSegment = !isFirst;
                isFirst = false;
                foreach (var element in Elements(track, "Trackpoint"))
                {
                    var beat = Number(Elements(element, "HeartRateBpm").FirstOrDefault(), "Value");
                    beats.Add(beat ?? 0);
                    if (ReadPoint(element) is { } point)
                    {
                        points.Add(point with { StartsSegment = startsSegment && points.Count > 0, HeartRate = HeartRate.Beat(beat) });
                        startsSegment = false;
                    }
                }
            }
        }

        var sport = activity.Attribute("Sport")?.Value switch
        {
            null => Sport.Unknown,
            "Running" => Sport.Running,
            _ => Sport.Other,
        };
        var heartRate = HeartRate.From(beats);
        var duration = TimeSpan.FromSeconds(laps.Sum(l => Number(l, "TotalTimeSeconds") ?? 0));
        if (points.Count > 1)
        {
            yield return Workout.FromTrack(new Track(TrackEditing.FillElevation(points)), null, sport, heartRate);
        }
        else if (duration > TimeSpan.Zero && Time(laps[0].Attribute("StartTime")?.Value) is { } start)
        {
            yield return new Workout
            {
                Sport = sport,
                StartedAt = start,
                DistanceMeters = laps.Sum(l => Number(l, "DistanceMeters") ?? 0),
                Duration = duration,
                HeartRate = heartRate,
            };
        }
    }

    private static TrackPoint? ReadPoint(XElement element)
    {
        var position = Elements(element, "Position").FirstOrDefault();
        return Number(position, "LatitudeDegrees") is { } latitude
            && Number(position, "LongitudeDegrees") is { } longitude
            && Geo.IsValid(latitude, longitude)
            && Time(Elements(element, "Time").FirstOrDefault()?.Value) is { } time
                ? new TrackPoint(latitude, longitude, Number(element, "AltitudeMeters"), time)
                : null;
    }

    private static IEnumerable<XElement> Elements(XElement? parent, string name) =>
        parent?.Elements().Where(e => e.Name.LocalName == name) ?? [];

    private static double? Number(XElement? parent, string name) =>
        double.TryParse(Elements(parent, name).FirstOrDefault()?.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var value)
            && double.IsFinite(value) ? value : null;

    private static DateTimeOffset? Time(string? text) =>
        DateTimeOffset.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var time) ? time : null;
}
