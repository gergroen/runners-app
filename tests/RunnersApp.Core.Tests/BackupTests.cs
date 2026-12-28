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
        var shoe = new Shoe { Id = Guid.CreateVersion7(), Name = "Blauw", StartMeters = 120_000, LimitMeters = 800_000 };
        var activity = ActivityFactory.FromTrack(track, "Loop", ActivityType.Race, ActivitySource.Recorded, TimeZoneInfo.Utc) with
        {
            Blocks = [new(BlockKind.Fast, TimeSpan.FromSeconds(100), 400, TimeSpan.FromSeconds(270)), new(BlockKind.Recovery, TimeSpan.FromSeconds(90), 150)],
            ShoeId = shoe.Id,
        };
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
            Meters = 8_000,
            Advice = "Rustig",
            Training = new TrainingStep(Guid.CreateVersion7(), "10km", 3),
            ActivityId = activity.Id,
        };
        var json = new Backup
        {
            ExportedAt = TestTracks.Start,
            Activities = [activity],
            Routes = [route],
            Plans = [plan],
            PlannedRuns = [planned, planned with { Id = Guid.CreateVersion7(), Plan = plan }],
            Shoes = [shoe],
            Tracks = new Dictionary<Guid, string> { [activity.Id] = TrackCodec.Encode(track) },
        }.ToJson();

        var backup = Backup.Parse(json);

        var restored = Assert.Single(backup.Activities);
        Assert.Equal(activity with { BestEfforts = [], Blocks = null }, restored with { BestEfforts = [], Blocks = null });
        Assert.Equal(activity.BestEfforts, restored.BestEfforts);
        Assert.Equal(activity.Blocks, restored.Blocks);
        Assert.Equal(shoe, Assert.Single(backup.Shoes));
        var restoredRoute = Assert.Single(backup.Routes);
        Assert.Equal(route with { Drawing = null }, restoredRoute with { Drawing = null });
        Assert.Equal(route.Drawing!, restoredRoute.Drawing!);
        var restoredPlan = Assert.Single(backup.Plans);
        Assert.Equal(plan with { Blocks = [] }, restoredPlan with { Blocks = [] });
        Assert.Equal(plan.Blocks, restoredPlan.Blocks);
        Assert.Equal(planned, backup.PlannedRuns[0]);
        Assert.Equal(plan.Blocks, backup.PlannedRuns[1].Plan!.Blocks);
        Assert.Equal(track.Points.Count, TrackCodec.Decode(backup.Tracks[activity.Id]).Points.Count);
    }

    [Fact]
    public void Older_backup_with_a_link_to_a_route_site_still_opens()
    {
        var backup = Backup.Parse("""{"version":1,"exportedAt":"2026-12-20T09:00:00Z","routes":[{"id":"0193e1a0-0000-7000-8000-000000000000","name":"Rondje plas","distanceMeters":0,"createdAt":"2026-12-20T09:00:00Z","link":{"provider":"RunnerMaps","routeId":"230997"}}]}""");

        var route = Assert.Single(backup.Routes);
        Assert.Equal("Rondje plas", route.Name);
        Assert.False(route.HasTrack);
        Assert.Empty(backup.Shoes);
    }

    [Fact]
    public void Reminder_comes_after_a_few_new_runs_and_not_too_often()
    {
        var now = TestTracks.Start;
        Assert.Null(BackupReminder.For(new AppSettings(), 2, now));
        Assert.Equal("Je hebt 3 loopjes en nog geen back-up.", BackupReminder.For(new AppSettings(), 3, now));
        Assert.Null(BackupReminder.For(new AppSettings { BackupAskedAt = now.AddDays(-13) }, 40, now));

        var settings = new AppSettings { BackedUpAt = now.AddDays(-20), BackupAskedAt = now.AddDays(-20), BackedUpRuns = 10 };
        Assert.Null(BackupReminder.For(settings, 12, now));
        Assert.StartsWith("4 nieuwe loopjes sinds je back-up van ", BackupReminder.For(settings, 14, now)!, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("")]
    [InlineData("""{"version":1,"exportedAt":"2026-12-20T09:00:00Z","routes":[{"id":"0193e1a0-0000-7000-8000-000000000000","name":"Kapot","distanceMeters":1,"createdAt":"2026-12-20T09:00:00Z","drawing":[{"latitude":52,"longitude":4,"leg":"Paths","line":"kapot"}]}]}""")]
    [InlineData("""{"version":2,"exportedAt":"2026-12-20T09:00:00Z","plannedRuns":[{"id":"0193e1a0-0000-7000-8000-000000000000","name":"Nergens","startsAt":"2026-12-27T10:00:00Z","latitude":520,"longitude":4}]}""")]
    [InlineData("""{"version":2,"exportedAt":"2026-12-20T09:00:00Z","plannedRuns":[{"id":"0193e1a0-0000-7000-8000-000000000000","name":"Half","startsAt":"2026-12-27T10:00:00Z","latitude":52}]}""")]
    [InlineData("""{"version":3,"exportedAt":"2026-12-20T09:00:00Z","plannedRuns":[{"id":"0193e1a0-0000-7000-8000-000000000000","name":"Kapot schema","startsAt":"2026-12-27T10:00:00Z","plan":{"id":"0193e1a0-0000-7000-8000-000000000000","name":"Leeg","repeats":1,"blocks":[]}}]}""")]
    [InlineData("""{"version":3,"exportedAt":"2026-12-20T09:00:00Z","shoes":[{"id":"0193e1a0-0000-7000-8000-000000000000","name":"Kapot","limitMeters":0}]}""")]
    [InlineData("""{"version":3,"exportedAt":"2026-12-20T09:00:00Z","activities":[{"id":"0193e1a0-0000-7000-8000-000000000000","title":"Loop","startedAt":"2026-12-20T09:00:00Z","distanceMeters":1000,"duration":"00:05:00","blocks":[{"kind":"Fast","duration":"00:00:00","meters":400}]}]}""")]
    [InlineData("[]")]
    [InlineData("{}")]
    [InlineData("""{"version":0,"exportedAt":"2026-12-20T09:00:00Z"}""")]
    [InlineData("""{"version":99,"exportedAt":"2026-12-20T09:00:00Z"}""")]
    [InlineData("""{"version":1,"exportedAt":"2026-12-20T09:00:00Z","tracks":{"0193e1a0-0000-7000-8000-000000000000":"kapot"}}""")]
    [InlineData("""{"version":1,"exportedAt":"2026-12-20T09:00:00Z","plans":[{"id":"0193e1a0-0000-7000-8000-000000000000","name":"Eindeloos","repeats":2000000000,"blocks":[{"kind":"Fast","meters":400}]}]}""")]
    [InlineData("""{"version":1,"exportedAt":"2026-12-20T09:00:00Z","plans":[{"id":"0193e1a0-0000-7000-8000-000000000000","name":"Zonder lengte","repeats":1,"blocks":[{"kind":"Fast"}]}]}""")]
    public void Unusable_backups_are_refused(string json) => Assert.Throws<FormatException>(() => Backup.Parse(json));
}
