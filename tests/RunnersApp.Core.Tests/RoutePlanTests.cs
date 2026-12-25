using RunnersApp.Core.Routes;
using RunnersApp.Core.Tracks;

namespace RunnersApp.Core.Tests;

public class RoutePlanTests
{
    private static readonly double Block = Geo.Distance(At(0, 0), At(1, 0));
    private static readonly double Side = Geo.Distance(At(0, 0), At(0, 1));

    private readonly List<PathTile> _loaded = [];

    [Fact]
    public async Task Route_follows_the_streets_instead_of_cutting_through()
    {
        var planner = new RoutePlanner(new PathNetwork(LoadAsync));
        var plan = await planner.CompleteAsync(RoutePlan.Empty.Add(At(1.1, 1.02), LegKind.Paths));
        Assert.Equal(1.1, Row(plan.Stops[0].Position), 0.001);
        Assert.Equal(1, Column(plan.Stops[0].Position), 0.001);

        plan = await planner.CompleteAsync(plan.Add(At(3, 4), LegKind.Paths));

        Assert.True(plan.IsComplete);
        Assert.Equal((1.9 * Block) + (3 * Side), plan.Track.DistanceMeters, 1.0);
        Assert.All(plan.Stops, s => Assert.Equal(LegProblem.None, s.Problem));

        // Elk vierkant hoeft maar een keer opgehaald te worden.
        Assert.Equal(_loaded.Count, _loaded.Distinct().Count());
    }

    [Fact]
    public async Task Straight_leg_ignores_the_streets()
    {
        var plan = await CompleteAsync(RoutePlan.Empty.Add(At(1, 1), LegKind.Paths).Add(At(3.3, 4.4), LegKind.Straight));

        Assert.Equal(Geo.Distance(At(1, 1), At(3.3, 4.4)), plan.Track.DistanceMeters, 0.5);
        Assert.Equal(3.3, Row(plan.Stops[1].Position), 0.0001);
    }

    [Fact]
    public async Task Points_on_the_same_street_need_no_crossing()
    {
        var plan = await CompleteAsync(RoutePlan.Empty.Add(At(2, 2.8), LegKind.Paths).Add(At(2, 2.3), LegKind.Paths));

        Assert.Equal(0.5 * Side, plan.Track.DistanceMeters, 0.5);
    }

    [Fact]
    public async Task Moving_a_point_only_changes_the_lines_next_to_it()
    {
        var plan = await CompleteAsync(Draw((1, 1), (1, 3), (3, 3), (3, 5)));

        var moved = await CompleteAsync(plan.Move(1, At(2, 1)));

        Assert.Equal((2 * Block) + (4 * Side), plan.Track.DistanceMeters, 1.0);
        Assert.Equal((2 * Block) + (4 * Side), moved.Track.DistanceMeters, 1.0);
        Assert.Contains(moved.Track.Points, p => Geo.Distance(p, At(2, 1)) < 1);
        Assert.DoesNotContain(plan.Track.Points, p => Geo.Distance(p, At(2, 1)) < 1);
        Assert.Same(plan.Stops[3].Line, moved.Stops[3].Line);
    }

    [Fact]
    public async Task Removing_a_point_reconnects_its_neighbours()
    {
        var plan = await CompleteAsync(Draw((1, 1), (1, 6), (2, 1)));

        var withoutMiddle = await CompleteAsync(plan.Remove(1));
        var withoutEnd = await CompleteAsync(plan.Remove(2));
        var withoutStart = await CompleteAsync(plan.Remove(0));

        Assert.Equal(Block, withoutMiddle.Track.DistanceMeters, 0.5);
        Assert.Equal(5 * Side, withoutEnd.Track.DistanceMeters, 0.5);
        Assert.Equal((5 * Side) + Block, withoutStart.Track.DistanceMeters, 0.5);
        Assert.Empty(withoutStart.Stops[0].Line);
    }

    [Fact]
    public async Task Split_keeps_the_line_and_adds_a_point_halfway()
    {
        var plan = await CompleteAsync(Draw((1, 1), (1, 5)));

        var split = plan.Split(1);

        Assert.True(split.IsComplete);
        Assert.Equal(3, split.Stops.Count);
        Assert.Equal(3, Column(split.Stops[1].Position), 0.01);
        Assert.Equal(plan.Track.DistanceMeters, split.Track.DistanceMeters, 0.1);
    }

    [Fact]
    public async Task Reverse_and_out_and_back_and_back_to_start()
    {
        var plan = await CompleteAsync(Draw((1, 1), (1, 3)).Add(At(2.5, 3.5), LegKind.Straight));
        var length = plan.Track.DistanceMeters;

        var reversed = plan.Reverse();
        Assert.True(reversed.IsComplete);
        Assert.Equal(length, reversed.Track.DistanceMeters, 0.1);
        Assert.Equal(plan.Track.Points[^1], reversed.Track.Points[0]);
        Assert.Equal(LegKind.Straight, reversed.Stops[1].Leg);
        Assert.Equal(LegKind.Paths, reversed.Stops[2].Leg);
        Assert.Equal(plan.Track.Points, reversed.Reverse().Track.Points);

        var thereAndBack = plan.OutAndBack();
        Assert.True(thereAndBack.IsComplete);
        Assert.Equal(2 * length, thereAndBack.Track.DistanceMeters, 0.1);

        var round = await CompleteAsync(plan.BackToStart(LegKind.Paths));
        Assert.Equal(0, Geo.Distance(round.Track.Points[0], round.Track.Points[^1]), 0.1);
    }

    [Fact]
    public async Task Missing_paths_become_a_straight_line_that_says_so()
    {
        var far = await CompleteAsync(Draw((1, 1), (40, 1)));
        Assert.Equal(LegProblem.NoPath, far.Stops[1].Problem);
        Assert.Equal(39 * Block, far.Track.DistanceMeters, 5.0);

        var offline = true;
        var planner = new RoutePlanner(new PathNetwork(tile => offline ? throw new MapServiceException("weg") : LoadAsync(tile)));
        var plan = await planner.CompleteAsync(Draw((1, 1), (2, 2)));
        Assert.Equal(LegProblem.Unavailable, plan.Stops[1].Problem);

        offline = false;
        plan = await planner.CompleteAsync(plan.Retry());
        Assert.Equal(LegProblem.None, plan.Stops[1].Problem);
        Assert.Equal(Block + Side, plan.Track.DistanceMeters, 0.5);
    }

    [Fact]
    public async Task Tap_beside_the_road_finds_the_nearest_path_that_leads_somewhere()
    {
        // Een los paadje ligt vlak bij de tik, maar je komt er niet mee weg.
        var network = Network([.. Enumerable.Range(0, 30).Select(i => PdokFiles.Path($"weg{i}", (0, i), (0, i + 1))), PdokFiles.Path("los", (0.3, 2), (0.3, 2.2))]);

        var snapped = await network.SnapAsync(At(0.31, 2.1));
        Assert.Equal(0, Row(snapped!.Position), 0.001);
        Assert.Equal(0.31 * Block, snapped.OffsetMeters, 1.0);

        Assert.NotNull(await network.SnapAsync(At(-1, 2)));
        Assert.Null(await network.SnapAsync(At(-2, 2)));
    }

    [Fact]
    public async Task Bridge_is_no_crossing()
    {
        var network = Network(PdokFiles.Path("brug", (1, 0), (1, 2)), PdokFiles.Path("pad", (0, 1), (2, 1)));

        Assert.Null(await FindAsync(network, At(0.5, 1), At(1, 0.2)));
        Assert.Null(await network.SnapAsync(At(6, 6)));
    }

    [Fact]
    public async Task Quiet_detour_beats_a_busy_road_and_a_motorway_is_never_used()
    {
        var network = Network(
            PdokFiles.Path("druk", (1, 2), (1, 4), "regionale weg"),
            PdokFiles.Path("om1", (1, 2), (1.2, 3), "overig", "voetgangers"),
            PdokFiles.Path("om2", (1.2, 3), (1, 4), "overig", "voetgangers"),
            PdokFiles.Path("snelweg", (1, 4), (1, 9), "autosnelweg", "snelverkeer"));

        var line = await FindAsync(network, At(1, 2), At(1, 4));

        Assert.Contains(line!, p => Math.Abs(Row(p) - 1.2) < 0.001);
        Assert.Null(await network.SnapAsync(At(1, 7)));
    }

    [Fact]
    public async Task Saved_drawing_can_be_edited_later()
    {
        var plan = await CompleteAsync(Draw((1, 1), (3, 2)).Add(At(4, 4), LegKind.Straight));

        var loaded = RoutePlan.Load(plan.Save());

        Assert.True(loaded.IsComplete);
        Assert.Equal(plan.Track.DistanceMeters, loaded.Track.DistanceMeters, 0.5);
        Assert.Equal(plan.Stops.Select(s => s.Leg), loaded.Stops.Select(s => s.Leg));
    }

    [Fact]
    public void Imported_line_gets_a_point_per_kilometer()
    {
        var track = new Track(TestTracks.Straight(5_200, 1_560));

        var plan = RoutePlan.FromTrack(track);

        Assert.Equal(6, plan.Stops.Count);
        Assert.True(plan.IsComplete);
        Assert.False(plan.Track.HasTime);
        Assert.Equal(track.DistanceMeters, plan.Track.DistanceMeters, 1.0);
        Assert.Empty(RoutePlan.FromTrack(new Track([])).Stops);
    }

    [Fact]
    public void Follower_keeps_its_place_on_the_way_back()
    {
        // Heen en terug over dezelfde weg: halverwege de terugweg is ook halverwege de heenweg.
        var follower = new RouteFollower(new Track([At(0, 0), At(8, 0), At(0, 0)]));
        for (var row = 0d; row <= 8; row += 0.5)
        {
            follower.Update(At(row, 0.05));
        }

        for (var row = 7.5; row >= 4; row -= 0.5)
        {
            follower.Update(At(row, 0.05));
        }

        Assert.Equal(12 * Block, follower.AlongMeters, 5.0);
        Assert.Equal(4 * Block, follower.LeftMeters, 5.0);
        Assert.False(follower.IsOffRoute);

        follower.Update(At(4, 1));
        Assert.True(follower.IsOffRoute);
        Assert.Equal(Side, follower.OffsetMeters!.Value, 1.0);
        Assert.Equal(12 * Block, follower.AlongMeters, 5.0);
    }

    private static TrackPoint At(double row, double column) =>
        new(PdokFiles.South + (row * PdokFiles.Step), PdokFiles.West + (column * PdokFiles.Step));

    private static double Row(TrackPoint point) => (point.Latitude - PdokFiles.South) / PdokFiles.Step;

    private static double Column(TrackPoint point) => (point.Longitude - PdokFiles.West) / PdokFiles.Step;

    private static RoutePlan Draw(params (double Row, double Column)[] points) =>
        points.Aggregate(RoutePlan.Empty, (plan, p) => plan.Add(At(p.Row, p.Column), LegKind.Paths));

    private static PathNetwork Network(params string[] paths) =>
        new(_ => Task.FromResult(Pdok.ReadPaths(PdokFiles.Bytes(PdokFiles.Collection(paths))).Segments));

    private static async Task<IReadOnlyList<TrackPoint>?> FindAsync(PathNetwork network, TrackPoint from, TrackPoint to) =>
        await network.FindAsync((await network.SnapAsync(from))!, (await network.SnapAsync(to))!);

    private Task<RoutePlan> CompleteAsync(RoutePlan plan) => new RoutePlanner(new PathNetwork(LoadAsync)).CompleteAsync(plan);

    private Task<IReadOnlyList<PathSegment>> LoadAsync(PathTile tile)
    {
        _loaded.Add(tile);

        // Alleen wat het vierkant raakt, net als de echte dienst.
        var (west, south, east, north) = tile.Bounds;
        return Task.FromResult<IReadOnlyList<PathSegment>>(
        [
            .. Pdok.ReadPaths(PdokFiles.Bytes(PdokFiles.Paths())).Segments.Where(s =>
                s.Points.Max(p => p.Longitude) >= west && s.Points.Min(p => p.Longitude) <= east
                && s.Points.Max(p => p.Latitude) >= south && s.Points.Min(p => p.Latitude) <= north),
        ]);
    }
}
