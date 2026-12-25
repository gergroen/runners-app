using RunnersApp.Core.Activities;
using RunnersApp.Core.Routes;
using RunnersApp.Core.Storage;
using RunnersApp.Core.Tracks;

namespace RunnersApp.Core.Tests;

public class BackupTests
{
    [Fact]
    public void Round_trip_keeps_all_data()
    {
        var track = new Track(TestTracks.Straight(1_200, 300));
        var activity = ActivityFactory.FromTrack(track, "Loop", ActivityType.Race, ActivitySource.Recorded, TimeZoneInfo.Utc);
        var route = new SavedRoute
        {
            Id = Guid.CreateVersion7(),
            Name = "Rondje",
            DistanceMeters = 5_000,
            CreatedAt = TestTracks.Start,
            Link = new RouteLink(RouteProvider.RunnerMaps, "230997"),
        };
        var json = new Backup
        {
            ExportedAt = TestTracks.Start,
            Activities = [activity],
            Routes = [route],
            Tracks = new Dictionary<Guid, string> { [activity.Id] = TrackCodec.Encode(track) },
        }.ToJson();

        var backup = Backup.Parse(json);

        var restored = Assert.Single(backup.Activities);
        Assert.Equal(activity with { BestEfforts = [] }, restored with { BestEfforts = [] });
        Assert.Equal(activity.BestEfforts, restored.BestEfforts);
        Assert.Equal(route, Assert.Single(backup.Routes));
        Assert.Equal(track.Points.Count, TrackCodec.Decode(backup.Tracks[activity.Id]).Points.Count);
    }

    [Theory]
    [InlineData("")]
    [InlineData("[]")]
    [InlineData("{}")]
    [InlineData("""{"version":0,"exportedAt":"2026-12-20T09:00:00Z"}""")]
    [InlineData("""{"version":99,"exportedAt":"2026-12-20T09:00:00Z"}""")]
    [InlineData("""{"version":1,"exportedAt":"2026-12-20T09:00:00Z","tracks":{"0193e1a0-0000-7000-8000-000000000000":"kapot"}}""")]
    public void Unusable_backups_are_refused(string json) => Assert.Throws<FormatException>(() => Backup.Parse(json));
}
