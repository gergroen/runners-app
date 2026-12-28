using System.IO.Compression;
using System.Text;
using RunnersApp.Core.Activities;
using RunnersApp.Core.Tracks;
using RunnersApp.Core.Workouts;
using FitSport = Dynastream.Fit.Sport;
using FitSubSport = Dynastream.Fit.SubSport;

namespace RunnersApp.Core.Tests;

public class WorkoutFileTests
{
    // Horloges bewaren hele seconden: 5:00/km met elke 10 meter een punt is precies 3 seconden.
    private static readonly List<TrackPoint> Run = TestTracks.Straight(5_200, 300);

    [Fact]
    public async Task Fit_file_from_garmins_own_encoder_gives_the_same_run()
    {
        var points = Run.Select((p, i) => p with { Elevation = 10 + (i / 100d) }).ToList();

        var workout = Assert.Single(await ReadAsync("loop.fit", WatchFiles.Fit(points))).Workout!;
        var track = (await workout.LoadTrackAsync())!;

        Assert.Equal(Sport.Running, workout.Sport);
        Assert.Equal(TestTracks.Start, workout.StartedAt);
        Assert.Equal(new HeartRate(151, 172), workout.HeartRate);
        Assert.Equal(points.Count, track.Points.Count);
        Assert.Equal(5_200, track.DistanceMeters, 0.5);
        Assert.Equal(TimeSpan.FromMinutes(26), track.MovingTime);
        Assert.All(track.Points.Zip(points), pair =>
        {
            Assert.Equal(pair.Second.Latitude, pair.First.Latitude, 1e-7);
            Assert.Equal(pair.Second.Longitude, pair.First.Longitude, 1e-7);
            Assert.Equal(pair.Second.Elevation!.Value, pair.First.Elevation!.Value, 0.11);
            Assert.Equal(pair.Second.Time, pair.First.Time);
        });
        Assert.Equal(Enumerable.Range(0, points.Count).Select(i => (int?)(140 + (i % 21))), track.Points.Select(p => p.HeartRate));
    }

    [Fact]
    public async Task Pause_on_the_watch_does_not_count_as_distance_or_time()
    {
        var points = TestTracks.Straight(1_000, 300);
        points.AddRange(TestTracks.Straight(1_000, 300, start: points[^1].Time!.Value.AddMinutes(10), fromMeters: 1_500));
        points[101] = points[101] with { StartsSegment = true };

        var workout = Assert.Single(await ReadAsync("pauze.fit", WatchFiles.Fit(points))).Workout!;

        Assert.Equal(2_000, workout.DistanceMeters, 0.5);
        Assert.Equal(TimeSpan.FromMinutes(10), workout.Duration);
        Assert.Equal(TimeSpan.FromMinutes(20), workout.Elapsed);
    }

    [Fact]
    public async Task Treadmill_run_becomes_an_activity_without_a_map()
    {
        var file = WatchFiles.Fit(Run, FitSport.Running, FitSubSport.Treadmill, distance: 10_010, seconds: 3_000);

        var workout = Assert.Single(await ReadAsync("loopband.fit", file)).Workout!;
        var activity = ActivityFactory.FromWorkout(workout, await workout.LoadTrackAsync(), "Loopband", TimeZoneInfo.Utc);

        Assert.False(activity.HasTrack);
        Assert.Equal(10_010, activity.DistanceMeters, 0.01);
        Assert.Equal(TimeSpan.FromMinutes(50), activity.Duration);
        Assert.Equal(new HeartRate(151, 172), activity.HeartRate);
        Assert.Equal("10k", Assert.Single(activity.BestEfforts).DistanceKey);
    }

    [Fact]
    public void Short_timestamps_match_the_official_decoder()
    {
        // Oudere horloges bewaren alleen de laatste vijf bits van de tijd. Hier loopt die een keer rond.
        byte[] records =
        [
            0x40, 0, 0, 0, 0, 1, 0, 1, 0x00, 0x00, 4,
            0x41, 0, 1, 0, 20, 3, 253, 4, 0x86, 0, 4, 0x85, 1, 4, 0x85,
            0x01, 0x45, 0x00, 0x00, 0x1E, 0x25, 0, 0, 0, 0x03, 0, 0, 0,
            0x42, 0, 1, 0, 20, 2, 0, 4, 0x85, 1, 4, 0x85,
            0x80 | (2 << 5) | 31, 0x25, 0, 1, 0, 0x03, 0, 0, 0,
            0x80 | (2 << 5) | 2, 0x25, 0, 2, 0, 0x03, 0, 0, 0,
        ];
        byte[] file = [14, 0x20, 0, 0, (byte)records.Length, 0, 0, 0, .. ".FIT"u8, 0, 0, .. records];
        var crc = file.Aggregate((ushort)0, Dynastream.Fit.CRC.Get16);
        file = [.. file, (byte)crc, (byte)(crc >> 8)];

        var expected = new List<DateTime>();
        var decoder = new Dynastream.Fit.Decode();
        var broadcaster = new Dynastream.Fit.MesgBroadcaster();
        decoder.MesgEvent += broadcaster.OnMesg;
        broadcaster.RecordMesgEvent += (_, e) => expected.Add(((Dynastream.Fit.RecordMesg)e.mesg).GetTimestamp().GetDateTime());
        using (var stream = new MemoryStream(file))
        {
            Assert.True(decoder.Read(stream));
        }

        var workout = Assert.Single(Fit.Read(file));

        Assert.Equal(3, expected.Count);
        Assert.Equal(new DateTimeOffset(expected[0], TimeSpan.Zero), workout.StartedAt);
        Assert.Equal(expected[2] - expected[0], workout.Elapsed);
    }

    [Fact]
    public async Task Fit_files_without_a_workout_are_named_but_skipped_in_a_zip()
    {
        var settings = WatchFiles.Fit(Run, type: Dynastream.Fit.File.Settings);

        Assert.Equal("In dit bestand staat geen training of route.", Assert.Single(await ReadAsync("settings.fit", settings)).Error);
        Assert.Single(await ReadAsync("alles.zip", WatchFiles.Zip(("settings.fit", settings), ("loop.fit", WatchFiles.Fit(Run)))));
    }

    [Fact]
    public async Task Tcx_file_gives_track_pause_and_heart_rate()
    {
        const string Tcx = """
            <?xml version="1.0" encoding="UTF-8"?>
            <TrainingCenterDatabase xmlns="http://www.garmin.com/xmlschemas/TrainingCenterDatabase/v2"><Activities>
              <Activity Sport="Running"><Id>2026-12-20T09:00:00.000Z</Id>
                <Lap StartTime="2026-12-20T09:00:00.000Z"><TotalTimeSeconds>60</TotalTimeSeconds><DistanceMeters>200</DistanceMeters>
                  <Track>
                    <Trackpoint><Time>2026-12-20T09:00:00.000Z</Time><Position><LatitudeDegrees>52.0</LatitudeDegrees><LongitudeDegrees>4.3</LongitudeDegrees></Position><AltitudeMeters>3</AltitudeMeters><HeartRateBpm><Value>140</Value></HeartRateBpm></Trackpoint>
                    <Trackpoint><Time>2026-12-20T09:00:30.000Z</Time><Position><LatitudeDegrees>52.001</LatitudeDegrees><LongitudeDegrees>4.3</LongitudeDegrees></Position><HeartRateBpm><Value>160</Value></HeartRateBpm></Trackpoint>
                  </Track>
                  <Track>
                    <Trackpoint><Time>2026-12-20T09:05:00.000Z</Time><Position><LatitudeDegrees>52.003</LatitudeDegrees><LongitudeDegrees>4.3</LongitudeDegrees></Position></Trackpoint>
                  </Track>
                </Lap>
                <Lap StartTime="2026-12-20T09:05:00.000Z"><Track>
                    <Trackpoint><Time>2026-12-20T09:05:30.000Z</Time><Position><LatitudeDegrees>52.004</LatitudeDegrees><LongitudeDegrees>4.3</LongitudeDegrees></Position></Trackpoint>
                </Track></Lap>
              </Activity></Activities></TrainingCenterDatabase>
            """;

        var workout = Assert.Single(await ReadAsync("loop.tcx", Encoding.UTF8.GetBytes(Tcx))).Workout!;
        var track = (await workout.LoadTrackAsync())!;

        Assert.Equal(Sport.Running, workout.Sport);
        Assert.Equal(new HeartRate(150, 160), workout.HeartRate);
        Assert.Equal([false, false, true, false], track.Points.Select(p => p.StartsSegment));
        Assert.Equal([140, 160, null, null], track.Points.Select(p => p.HeartRate));
        Assert.Equal(222, track.DistanceMeters, 1.0);
    }

    [Fact]
    public async Task Apple_health_export_gives_runs_with_their_route()
    {
        // De GPS begint hier twee minuten na de start van de training.
        var route = TestTracks.Straight(5_200, 300, start: TestTracks.Start.AddMinutes(2));
        var results = await ReadAsync("export.zip", WatchFiles.AppleExport(Gpx.Write("Route", new Track(route))));

        Assert.All(results, r => Assert.Null(r.Error));
        Assert.Equal([Sport.Running, Sport.Other, Sport.Running], results.Select(r => r.Workout!.Sport));
        var run = results[0].Workout!;
        Assert.Equal(new DateTimeOffset(2026, 12, 20, 10, 0, 0, TimeSpan.FromHours(1)), run.StartedAt);
        Assert.Equal(5_210, run.DistanceMeters, 0.01);
        Assert.Equal(TimeSpan.FromMinutes(27.5), run.Duration);
        Assert.Equal(new HeartRate(147, 175), run.HeartRate);
        var activity = ActivityFactory.FromWorkout(run, await run.LoadTrackAsync(), "Loop", TimeZoneInfo.Utc);
        Assert.True(activity.HasTrack);
        Assert.Equal(5_200, activity.DistanceMeters, 0.5);
        Assert.Equal(TestTracks.Start, activity.StartedAt);

        var old = results[2].Workout!;
        Assert.Equal(4_828, old.DistanceMeters, 0.1);
        Assert.Null(await old.LoadTrackAsync());
    }

    [Fact]
    public async Task Apple_health_run_with_an_empty_route_keeps_distance_and_time()
    {
        var results = await ReadAsync("export.zip", WatchFiles.AppleExport("<gpx version=\"1.1\"><trk><trkseg/></trk></gpx>"));

        var run = results[0].Workout!;
        var activity = ActivityFactory.FromWorkout(run, await run.LoadTrackAsync(), "Loop", TimeZoneInfo.Utc);

        Assert.False(activity.HasTrack);
        Assert.Equal(5_210, activity.DistanceMeters, 0.01);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(7)]
    [InlineData(100)]
    [InlineData(1 << 20)]
    public async Task Apple_workouts_are_found_however_the_data_is_cut_up(int chunk)
    {
        const string Text = """
            <Record a="1"/><Workout a="x>y"><WorkoutEvent b="1"/></Workout><Workout a="1"/><WorkoutRoute/>
            <Workout a="é"></Workout><Work
            """;
        var found = new List<string>();

        await foreach (var xml in AppleHealth.FindWorkoutsAsync(new ChunkedStream(Encoding.UTF8.GetBytes(Text), chunk), TestContext.Current.CancellationToken))
        {
            found.Add(xml);
        }

        Assert.Equal(["<Workout a=\"x>y\"><WorkoutEvent b=\"1\"/></Workout>", "<Workout a=\"1\"/>", "<Workout a=\"é\"></Workout>"], found);
    }

    [Fact]
    public async Task Zip_may_contain_every_format_packed_or_not()
    {
        var gpx = Encoding.UTF8.GetBytes(Gpx.Write("Met naam", new Track(Run)));
        using var packed = new MemoryStream();
        using (var gzip = new GZipStream(packed, CompressionMode.Compress, leaveOpen: true))
        {
            gzip.Write(WatchFiles.Fit(Run));
        }

        var results = await ReadAsync("alles.zip", WatchFiles.Zip(
            ("activities/1.fit.gz", packed.ToArray()),
            ("activities/2.gpx", gpx),
            ("activities.csv", "a,b"u8.ToArray()),
            ("__MACOSX/._2.gpx", "rommel"u8.ToArray()),
            ("kapot.fit", "geen fit"u8.ToArray()),
            ("UploadedFiles_0.zip", WatchFiles.Zip(("3.fit", WatchFiles.Fit(Run, FitSport.Cycling))))));

        Assert.Equal(["1.fit.gz", "2.gpx", "kapot.fit", "3.fit"], results.Select(r => r.FileName));
        Assert.Equal([Sport.Running, Sport.Unknown, null, Sport.Other], results.Select(r => r.Workout?.Sport));
        Assert.Equal("Met naam", results[1].Workout!.Name);
        Assert.NotNull(results[2].Error);
        Assert.Equal(5_200, (await results[0].Workout!.LoadTrackAsync())!.DistanceMeters, 1.0);
    }

    [Fact]
    public async Task Gpx_from_a_watch_gives_sport_and_heart_rate()
    {
        const string Xml = """
            <gpx version="1.1" xmlns="http://www.topografix.com/GPX/1/1" xmlns:x="http://www.garmin.com/xmlschemas/TrackPointExtension/v1">
              <trk><type>trail_running</type><trkseg>
                <trkpt lat="52" lon="4.3"><time>2026-12-20T09:00:00Z</time><extensions><x:TrackPointExtension><x:hr>120</x:hr></x:TrackPointExtension></extensions></trkpt>
                <trkpt lat="52.001" lon="4.3"><time>2026-12-20T09:00:30Z</time><extensions><x:TrackPointExtension><x:hr>130</x:hr></x:TrackPointExtension></extensions></trkpt>
              </trkseg></trk></gpx>
            """;

        var workout = Assert.Single(await ReadAsync("Rondje.gpx", Encoding.UTF8.GetBytes(Xml))).Workout!;

        Assert.Equal((Sport.Running, "Rondje", new HeartRate(125, 130)), (workout.Sport, workout.Name, workout.HeartRate));
        Assert.Equal([120, 130], (await workout.LoadTrackAsync())!.Points.Select(p => p.HeartRate));
    }

    [Fact]
    public async Task Damaged_files_give_an_error_instead_of_a_crash()
    {
        var fit = WatchFiles.Fit(Run);
        var zip = WatchFiles.Zip(("loop.fit", fit));

        Assert.NotNull(Assert.Single(await ReadAsync("half.fit", fit[..(fit.Length / 2)])).Error);
        await Assert.ThrowsAsync<ImportException>(() => ReadAsync("half.zip", zip[..(zip.Length / 2)]));
        Assert.NotNull(Assert.Single(await ReadAsync("foto.gpx", "geen xml"u8.ToArray())).Error);
        Assert.NotNull(Assert.Single(await ReadAsync("leeg.gpx", [])).Error);
        Assert.NotNull(Assert.Single(await ReadAsync("leeg.zip", WatchFiles.Zip(("lees.txt", "x"u8.ToArray())))).Error);

        // Willekeurige schade mag nooit iets anders geven dan een resultaat of een nette melding.
        var random = new Random(1);
        for (var i = 0; i < 500; i++)
        {
            var damaged = (byte[])fit.Clone();
            for (var j = 0; j < 5; j++)
            {
                damaged[random.Next(14, damaged.Length)] = (byte)random.Next(256);
            }

            _ = await ReadAsync("kapot.fit", damaged);
        }
    }

    private static async Task<List<ImportResult>> ReadAsync(string name, byte[] content)
    {
        var results = new List<ImportResult>();
        await foreach (var result in WorkoutFiles.ReadAsync(name, new MemoryStream(content), TestContext.Current.CancellationToken))
        {
            results.Add(result);
        }

        return results;
    }

    private sealed class ChunkedStream(byte[] data, int chunk) : MemoryStream(data)
    {
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            base.ReadAsync(buffer[..Math.Min(chunk, buffer.Length)], cancellationToken);
    }
}
