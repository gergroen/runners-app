using RunnersApp.Core.Activities;
using RunnersApp.Core.Intervals;
using RunnersApp.Core.Planning;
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
            Drawing = RoutePlan.FromTrack(track).Save(),
        };
        var plan = new IntervalPlan
        {
            Id = Guid.CreateVersion7(),
            Name = "Baan",
            WarmUp = TimeSpan.FromMinutes(10),
            Repeats = 8,
            Blocks = [new(BlockKind.Fast, Meters: 400, Pace: TimeSpan.FromSeconds(270)), new(BlockKind.Recovery, TimeSpan.FromSeconds(90))],
        };
        var planned = new PlannedRun
        {
            Id = Guid.CreateVersion7(),
            Name = "Zondagloop",
            StartsAt = new DateTimeOffset(2026, 12, 27, 10, 0, 0, TimeSpan.FromHours(1)),
            RouteId = route.Id,
            PlanId = plan.Id,
            Place = "Station",
            Latitude = 52.1,
            Longitude = 4.3,
        };
        var json = new Backup
        {
            ExportedAt = TestTracks.Start,
            Activities = [activity],
            Routes = [route],
            Plans = [plan],
            PlannedRuns = [planned],
            Tracks = new Dictionary<Guid, string> { [activity.Id] = TrackCodec.Encode(track) },
        }.ToJson();

        var backup = Backup.Parse(json);

        var restored = Assert.Single(backup.Activities);
        Assert.Equal(activity with { BestEfforts = [] }, restored with { BestEfforts = [] });
        Assert.Equal(activity.BestEfforts, restored.BestEfforts);
        var restoredRoute = Assert.Single(backup.Routes);
        Assert.Equal(route with { Drawing = null }, restoredRoute with { Drawing = null });
        Assert.Equal(route.Drawing!, restoredRoute.Drawing!);
        var restoredPlan = Assert.Single(backup.Plans);
        Assert.Equal(plan with { Blocks = [] }, restoredPlan with { Blocks = [] });
        Assert.Equal(plan.Blocks, restoredPlan.Blocks);
        Assert.Equal(planned, Assert.Single(backup.PlannedRuns));
        Assert.Equal(track.Points.Count, TrackCodec.Decode(backup.Tracks[activity.Id]).Points.Count);
    }

    [Fact]
    public void Older_backup_with_a_link_to_a_route_site_still_opens()
    {
        var backup = Backup.Parse("""{"version":1,"exportedAt":"2026-12-20T09:00:00Z","routes":[{"id":"0193e1a0-0000-7000-8000-000000000000","name":"Rondje plas","distanceMeters":0,"createdAt":"2026-12-20T09:00:00Z","link":{"provider":"RunnerMaps","routeId":"230997"}}]}""");

        var route = Assert.Single(backup.Routes);
        Assert.Equal("Rondje plas", route.Name);
        Assert.False(route.HasTrack);
    }

    [Theory]
    [InlineData("")]
    [InlineData("""{"version":1,"exportedAt":"2026-12-20T09:00:00Z","routes":[{"id":"0193e1a0-0000-7000-8000-000000000000","name":"Kapot","distanceMeters":1,"createdAt":"2026-12-20T09:00:00Z","drawing":[{"latitude":52,"longitude":4,"leg":"Paths","line":"kapot"}]}]}""")]
    [InlineData("""{"version":2,"exportedAt":"2026-12-20T09:00:00Z","plannedRuns":[{"id":"0193e1a0-0000-7000-8000-000000000000","name":"Nergens","startsAt":"2026-12-27T10:00:00Z","latitude":520,"longitude":4}]}""")]
    [InlineData("""{"version":2,"exportedAt":"2026-12-20T09:00:00Z","plannedRuns":[{"id":"0193e1a0-0000-7000-8000-000000000000","name":"Half","startsAt":"2026-12-27T10:00:00Z","latitude":52}]}""")]
    [InlineData("[]")]
    [InlineData("{}")]
    [InlineData("""{"version":0,"exportedAt":"2026-12-20T09:00:00Z"}""")]
    [InlineData("""{"version":99,"exportedAt":"2026-12-20T09:00:00Z"}""")]
    [InlineData("""{"version":1,"exportedAt":"2026-12-20T09:00:00Z","tracks":{"0193e1a0-0000-7000-8000-000000000000":"kapot"}}""")]
    [InlineData("""{"version":1,"exportedAt":"2026-12-20T09:00:00Z","plans":[{"id":"0193e1a0-0000-7000-8000-000000000000","name":"Eindeloos","repeats":2000000000,"blocks":[{"kind":"Fast","meters":400}]}]}""")]
    [InlineData("""{"version":1,"exportedAt":"2026-12-20T09:00:00Z","plans":[{"id":"0193e1a0-0000-7000-8000-000000000000","name":"Zonder lengte","repeats":1,"blocks":[{"kind":"Fast"}]}]}""")]
    public void Unusable_backups_are_refused(string json) => Assert.Throws<FormatException>(() => Backup.Parse(json));
}
