using System.Globalization;
using System.IO.Compression;
using System.Text;
using Dynastream.Fit;
using RunnersApp.Core.Tracks;
using FitDateTime = Dynastream.Fit.DateTime;

namespace RunnersApp.Core.Tests;

/// <summary>Bestanden zoals horloges ze maken. De FIT-bestanden komen uit de officiele SDK van Garmin.</summary>
internal static class WatchFiles
{
    public static byte[] Fit(
        IReadOnlyList<TrackPoint> points,
        Sport sport = Sport.Running,
        SubSport subSport = SubSport.Generic,
        double distance = 0,
        double seconds = 0,
        Dynastream.Fit.File type = Dynastream.Fit.File.Activity)
    {
        using var stream = new MemoryStream();
        var encoder = new Encode(ProtocolVersion.V20);
        encoder.Open(stream);
        var fileId = new FileIdMesg();
        fileId.SetType(type);
        fileId.SetManufacturer(Manufacturer.Garmin);
        encoder.Write(fileId);

        var start = points[0].Time!.Value;
        encoder.Write(Timer(start, EventType.Start));
        for (var i = 0; i < points.Count; i++)
        {
            if (points[i].StartsSegment)
            {
                encoder.Write(Timer(points[i - 1].Time!.Value, EventType.StopAll));
                encoder.Write(Timer(points[i].Time!.Value, EventType.Start));
            }

            var record = new RecordMesg();
            record.SetTimestamp(Time(points[i].Time!.Value));
            if (subSport != SubSport.Treadmill)
            {
                record.SetPositionLat(Semicircles(points[i].Latitude));
                record.SetPositionLong(Semicircles(points[i].Longitude));
            }

            if (points[i].Elevation is { } elevation)
            {
                record.SetEnhancedAltitude((float)elevation);
            }

            record.SetHeartRate((byte)(140 + (i % 21)));
            encoder.Write(record);
        }

        var session = new SessionMesg();
        session.SetStartTime(Time(start));
        session.SetTimestamp(Time(points[^1].Time!.Value));
        session.SetSport(sport);
        session.SetSubSport(subSport);
        session.SetTotalDistance((float)distance);
        session.SetTotalTimerTime((float)seconds);
        session.SetTotalElapsedTime((float)(seconds + 30));
        session.SetAvgHeartRate(151);
        session.SetMaxHeartRate(172);
        encoder.Write(session);
        encoder.Close();
        return stream.ToArray();
    }

    /// <summary>Een export van Apple Gezondheid; de opbouw komt uit een echte export van iOS 18.</summary>
    public static byte[] AppleExport(string routeGpx, int measurements = 1000, params (string Name, byte[] Content)[] others)
    {
        var xml = new StringBuilder("""
            <?xml version="1.0" encoding="UTF-8"?>
            <!DOCTYPE HealthData [
            <!ELEMENT HealthData (ExportDate,Me,(Record|Workout)*)>
            <!ELEMENT Workout ((MetadataEntry|WorkoutEvent|WorkoutRoute|WorkoutStatistics)*)>
            ]>
            <HealthData locale="nl_NL">
             <ExportDate value="2026-12-24 10:00:00 +0100"/>

            """);
        for (var i = 0; i < measurements; i++)
        {
            xml.Append(CultureInfo.InvariantCulture, $" <Record type=\"HKQuantityTypeIdentifierStepCount\" sourceName=\"Apple Watch\" unit=\"count\" startDate=\"2026-12-20 10:00:00 +0100\" endDate=\"2026-12-20 10:01:00 +0100\" value=\"{i}\"/>\n");
        }

        xml.Append("""
             <Workout workoutActivityType="HKWorkoutActivityTypeRunning" duration="27.5" durationUnit="min" sourceName="Apple Watch van Zoë" device="&lt;&lt;HKDevice: 0x3008e00a0&gt;, name:Apple Watch&gt;" creationDate="2026-12-20 10:28:13 +0100" startDate="2026-12-20 10:00:00 +0100" endDate="2026-12-20 10:28:06 +0100">
              <MetadataEntry key="HKIndoorWorkout" value="0"/>
              <WorkoutEvent type="HKWorkoutEventTypePause" date="2026-12-20 10:28:06 +0100"/>
              <WorkoutActivity uuid="AB7E" startDate="2026-12-20 10:00:00 +0100" endDate="2026-12-20 10:28:06 +0100" duration="27.5" durationUnit="min">
               <WorkoutStatistics type="HKQuantityTypeIdentifierHeartRate" average="99" minimum="82" maximum="100" unit="count/min"/>
              </WorkoutActivity>
              <WorkoutStatistics type="HKQuantityTypeIdentifierHeartRate" average="147.282" minimum="82" maximum="175" unit="count/min"/>
              <WorkoutStatistics type="HKQuantityTypeIdentifierDistanceWalkingRunning" sum="5.21" unit="km"/>
              <WorkoutRoute sourceName="Apple Watch"><FileReference path="/workout-routes/route_2026-12-20_10.28am.gpx"/></WorkoutRoute>
             </Workout>
             <Workout workoutActivityType="HKWorkoutActivityTypeCycling" duration="60" durationUnit="min" totalDistance="20" totalDistanceUnit="km" startDate="2026-12-21 10:00:00 +0100" endDate="2026-12-21 11:00:00 +0100"/>
             <Workout workoutActivityType="HKWorkoutActivityTypeRunning" duration="30" durationUnit="min" totalDistance="3" totalDistanceUnit="mi" startDate="2020-05-01 18:00:00 +0200" endDate="2020-05-01 18:31:00 +0200"/>
            </HealthData>
            """);
        return Zip(
        [
            .. others,
            ("apple_health_export/exporteren.xml", Encoding.UTF8.GetBytes(xml.ToString())),
            ("apple_health_export/export_cda.xml", "<ClinicalDocument/>"u8.ToArray()),
            ("apple_health_export/workout-routes/route_2026-12-20_10.28am.gpx", Encoding.UTF8.GetBytes(routeGpx)),
        ]);
    }

    public static byte[] Zip(params (string Name, byte[] Content)[] files)
    {
        using var stream = new MemoryStream();
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Create))
        {
            foreach (var (name, content) in files)
            {
                using var entry = archive.CreateEntry(name).Open();
                entry.Write(content);
            }
        }

        return stream.ToArray();
    }

    private static EventMesg Timer(DateTimeOffset time, EventType type)
    {
        var message = new EventMesg();
        message.SetTimestamp(Time(time));
        message.SetEvent(Event.Timer);
        message.SetEventType(type);
        return message;
    }

    private static FitDateTime Time(DateTimeOffset time) => new(time.UtcDateTime);

    private static int Semicircles(double degrees) => (int)Math.Round(degrees / 180 * (1L << 31));
}
