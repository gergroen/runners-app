using RunnersApp.Core.Tracks;

namespace RunnersApp.Core.Tests;

public class TrackCodecTests
{
    [Fact]
    public void Round_trip_keeps_everything()
    {
        TrackPoint[] points =
        [
            new(52.010702, 4.296751, 1.5, TestTracks.Start, HeartRate: 141),
            new(-33.856781, 151.215297, -4.2, TestTracks.Start.AddMilliseconds(1_250)),
            new(52.010171, 4.297213, 12, TestTracks.Start.AddSeconds(9), StartsSegment: true),
        ];

        Assert.Equal(points, TrackCodec.Decode(TrackCodec.Encode(new Track(points))).Points);
    }

    [Fact]
    public void Location_only_leaves_out_everything_else()
    {
        var track = new Track(TestTracks.Straight(100, 300).Select(p => p with { HeartRate = 150 }));
        var decoded = TrackCodec.Decode(TrackCodec.Encode(track, locationOnly: true));

        Assert.False(decoded.HasHeartRate);
        Assert.All(decoded.Points, p => Assert.Null(p.Time));
        Assert.All(decoded.Points, p => Assert.Null(p.Elevation));
        Assert.Equal(100, decoded.DistanceMeters, 3.0);
    }

    [Fact]
    public void Stays_compact()
    {
        var track = new Track(TestTracks.Straight(42_200, 300, step: 3));

        Assert.True(TrackCodec.Encode(track).Length < track.Points.Count * 12);
    }

    [Theory]
    [InlineData("")]
    [InlineData("?")]
    [InlineData("geen spoor")]
    [InlineData("~~~~~~~~~~~~~~~~~~~~~~~~~~~~~")]
    [InlineData("?_____________?")]
    public void Damaged_text_is_refused(string text) =>
        Assert.Throws<FormatException>(() => TrackCodec.Decode(text));

    [Fact]
    public void Truncated_track_is_refused()
    {
        var text = TrackCodec.Encode(new Track(TestTracks.Straight(100, 300)));

        Assert.Throws<FormatException>(() => TrackCodec.Decode(text[..^5]));
    }
}
