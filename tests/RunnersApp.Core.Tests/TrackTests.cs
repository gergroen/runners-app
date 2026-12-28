using RunnersApp.Core.Tracks;

namespace RunnersApp.Core.Tests;

public class TrackTests
{
    [Fact]
    public void Distance_matches_a_known_pair()
    {
        // Dom van Utrecht naar de Martinitoren in Groningen: ongeveer 159 km hemelsbreed.
        var meters = Geo.Distance(new TrackPoint(52.0907, 5.1214), new TrackPoint(53.2193, 6.5680));

        Assert.InRange(meters, 157_000, 161_000);
    }

    [Fact]
    public void Even_run_gives_distance_time_and_even_splits()
    {
        var track = new Track(TestTracks.Straight(5_200, secondsPerKm: 300));

        Assert.Equal(5_200, track.DistanceMeters, 0.5);
        Assert.Equal(1_560, track.MovingTime.TotalSeconds, 1.0);
        var splits = track.Splits();
        Assert.Equal(6, splits.Count);
        Assert.All(splits, s => Assert.Equal(300, s.Pace!.Value.TotalSeconds, 0.5));
        Assert.Equal(200, splits[^1].DistanceMeters, 0.5);
    }

    [Fact]
    public void Best_effort_finds_the_fast_middle_part()
    {
        var points = TestTracks.Straight(2_000, 360);
        points.AddRange(TestTracks.Straight(1_000, 240, start: points[^1].Time, fromMeters: 2_000).Skip(1));
        points.AddRange(TestTracks.Straight(2_100, 360, start: points[^1].Time, fromMeters: 3_000).Skip(1));

        var efforts = new Track(points).BestEfforts().ToDictionary(e => e.DistanceKey, e => e.Duration.TotalSeconds);

        Assert.Equal(["1k", "5k"], efforts.Keys);
        Assert.Equal(240, efforts["1k"], 0.5);
        Assert.Equal((4 * 360) + 240, efforts["5k"], 1.0);
    }

    [Fact]
    public void Standing_still_counts_for_elapsed_and_records_but_not_for_pace()
    {
        var points = TestTracks.Straight(500, 300);
        points.AddRange(TestTracks.Straight(600, 300, start: points[^1].Time!.Value.AddSeconds(120), fromMeters: 500));

        var track = new Track(points);

        Assert.Equal(330, track.MovingTime.TotalSeconds, 1.0);
        Assert.Equal(450, track.Elapsed.TotalSeconds, 1.0);
        Assert.Equal(300 + 120, track.BestEfforts().Single().Duration.TotalSeconds, 1.0);
    }

    [Fact]
    public void Jump_to_a_new_segment_adds_no_distance()
    {
        var points = TestTracks.Straight(1_000, 300);
        var second = TestTracks.Straight(1_000, 300, start: points[^1].Time!.Value.AddMinutes(5), fromMeters: 3_000);
        second[0] = second[0] with { StartsSegment = true };

        var track = new Track([.. points, .. second]);

        Assert.Equal(2_000, track.DistanceMeters, 0.5);
        Assert.Equal(600, track.MovingTime.TotalSeconds, 1.0);
    }

    [Fact]
    public void Elevation_gain_ignores_gps_noise()
    {
        double[] heights = [0, 1, 0, 1.5, 0.5, 10, 9, 10.5, 2, 6];
        var track = new Track(heights.Select((h, i) => new TrackPoint(52 + (i * 0.001), 4.3, h, TestTracks.Start.AddMinutes(i))));

        Assert.Equal(14, track.ElevationGainMeters, 0.01);
    }

    [Fact]
    public void Clock_going_backwards_never_gives_negative_time()
    {
        var points = TestTracks.Straight(1_500, 300);
        points[80] = points[80] with { Time = TestTracks.Start.AddHours(-1) };

        var track = new Track(points);

        Assert.All(track.BestEfforts(), e => Assert.True(e.Duration > TimeSpan.Zero));
        Assert.True(track.Elapsed >= TimeSpan.Zero);
    }

    [Fact]
    public void Gps_jump_never_becomes_a_record()
    {
        // 1.500 m in 5:00/km, een sprong van 600 m in een seconde, en weer 1.500 m.
        var points = TestTracks.Straight(1_500, 300);
        points.AddRange(TestTracks.Straight(1_500, 300, start: points[^1].Time!.Value.AddSeconds(1), fromMeters: 2_100));

        var effort = Assert.Single(new Track(points).BestEfforts());

        Assert.Equal("1k", effort.DistanceKey);
        Assert.Equal(300, effort.Duration.TotalSeconds, 0.5);
    }

    [Fact]
    public void Impossible_speed_is_not_a_record() =>
        Assert.Empty(new Track(TestTracks.Straight(3_000, secondsPerKm: 60)).BestEfforts());

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void Tiny_tracks_are_harmless(int count)
    {
        var track = new Track(TestTracks.Straight(10, 300).Take(count));

        Assert.Equal(0, track.DistanceMeters);
        Assert.Empty(track.Splits());
        Assert.Empty(track.BestEfforts());
    }

    [Fact]
    public void Profile_shows_pace_height_and_heart_rate_along_the_way()
    {
        // Twee kilometer: eerst 5:00 per kilometer op 0 meter, dan 4:00 op 10 meter hoogte.
        var points = TestTracks.Straight(1_000, 300).Select(p => p with { HeartRate = 140 }).ToList();
        points.AddRange(TestTracks.Straight(1_000, 240, start: points[^1].Time, fromMeters: 1_000).Skip(1).Select(p => p with { Elevation = 10, HeartRate = 160 }));

        var profile = new Track(points).Profile(40);

        Assert.Equal(40, profile.Count);
        Assert.Equal((0, 50), (profile[0].FromMeters, Math.Round(profile[0].ToMeters)));
        Assert.Equal((300, 0d, 140), (Math.Round(profile[5].Pace!.Value.TotalSeconds), profile[5].Elevation, profile[5].HeartRate));
        Assert.Equal((240, 10d, 160), (Math.Round(profile[35].Pace!.Value.TotalSeconds), profile[35].Elevation, profile[35].HeartRate));
    }

    [Fact]
    public void Profile_leaves_out_what_was_not_measured()
    {
        var bare = new Track(TestTracks.Straight(1_000, 300).Select(p => new TrackPoint(p.Latitude, p.Longitude)));

        Assert.All(bare.Profile(10), s => Assert.Equal((null, null, null), (s.Pace, s.Elevation, s.HeartRate)));
        Assert.Empty(new Track(TestTracks.Straight(50, 300)).Profile(10));
        Assert.Empty(new Track([]).Profile(10));
    }

    [Fact]
    public void Simplify_keeps_the_shape_and_drops_straight_points()
    {
        var points = TestTracks.Straight(1_000, 300);
        var corner = points[^1];
        points.Add(corner with { Longitude = corner.Longitude + 0.01 });

        Assert.Equal(3, TrackEditing.Simplify(new Track(points), 3).Points.Count);
    }

    [Fact]
    public void Hiding_the_ends_also_hides_passing_by_halfway()
    {
        // Heen en weer langs de voordeur: 500 m noord, terug, 500 m zuid, terug.
        var north = TestTracks.Straight(500, 300);
        var south = north.Select(p => p with { Latitude = 104 - p.Latitude }).ToList();
        var track = new Track([.. north, .. north.AsEnumerable().Reverse(), .. south, .. south.AsEnumerable().Reverse()]);

        var hidden = TrackEditing.HideEnds(track, 200);

        Assert.NotEmpty(hidden.Points);
        Assert.All(hidden.Points, p => Assert.True(Geo.Distance(track.Points[0], p) >= 200));
        Assert.Single(hidden.Points, p => p.StartsSegment);
    }
}
