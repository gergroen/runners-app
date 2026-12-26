using System.Text.Json;
using RunnersApp.Core.Activities;
using RunnersApp.Core.Intervals;
using RunnersApp.Core.Storage;
using RunnersApp.Core.Tracks;

namespace RunnersApp.Core.Tests;

public class IntervalLayoutTests
{
    private static readonly PaceGuess Paces = new(TimeSpan.FromMinutes(6), TimeSpan.FromMinutes(5));

    /// <summary>Warming-up 6:00 (1 km), 2 x (tempo 400 m, herstel 1:30 (250 m)), cooling-down 3:00 (500 m): samen 2,8 km.</summary>
    private static readonly IntervalPlan Plan = new()
    {
        Id = Guid.NewGuid(),
        Name = "Proef",
        WarmUp = TimeSpan.FromMinutes(6),
        Repeats = 2,
        Blocks = [new(BlockKind.Fast, Meters: 400), new(BlockKind.Recovery, TimeSpan.FromSeconds(90))],
        CoolDown = TimeSpan.FromMinutes(3),
    };

    [Fact]
    public void Blocks_follow_each_other_along_the_route()
    {
        var layout = IntervalLayout.For(Plan, 5_000, Paces);

        Assert.Equal(2_800, layout.EndMeters, 0.01);
        Assert.Equal([0, 1_000, 1_400, 1_650, 2_050, 2_300], layout.Stretches.Select(s => Math.Round(s.From, 3)));
        Assert.Equal([1_000, 1_400, 1_650, 2_050, 2_300, 2_800], layout.Stretches.Select(s => Math.Round(s.To, 3)));
        Assert.Equal([0, 1, 1, 2, 2, 0], layout.Stretches.Select(s => s.Step.Round));
    }

    [Fact]
    public void Schedule_longer_than_the_route_stops_at_the_finish()
    {
        var layout = IntervalLayout.For(Plan, 1_500, Paces);

        Assert.Equal(3, layout.Stretches.Count);
        Assert.Equal(1_500, layout.Stretches[^1].To);
        Assert.Equal(2_800, layout.EndMeters, 0.01);
    }

    [Fact]
    public void Target_pace_goes_before_the_estimate()
    {
        var plan = Plan with { WarmUp = null, CoolDown = null, Repeats = 1, Blocks = [new(BlockKind.Fast, TimeSpan.FromMinutes(4), Pace: TimeSpan.FromMinutes(4))] };

        Assert.Equal(1_000, IntervalLayout.For(plan, 5_000, Paces).EndMeters, 0.01);
    }

    [Fact]
    public void During_the_run_the_rest_moves_along_with_the_runner()
    {
        var progress = new IntervalProgress(Plan);

        // Halverwege de warming-up, maar langzamer dan gedacht: pas 400 meter ver.
        progress.Advance(TimeSpan.FromMinutes(3), 400);
        var layout = IntervalLayout.For(progress, TimeSpan.FromMinutes(3), 400, 400, 5_000, Paces);
        Assert.Equal((400, 900), (Math.Round(layout.Stretches[0].From, 3), Math.Round(layout.Stretches[0].To, 3)));

        // Honderd meter in het eerste tempoblok; de loper heeft op de route een stukje omgelopen.
        progress.Advance(TimeSpan.FromMinutes(6), 850);
        layout = IntervalLayout.For(progress, TimeSpan.FromMinutes(6.5), 950, 900, 5_000, Paces);
        Assert.Equal(BlockKind.Fast, layout.Stretches[0].Step.Block.Kind);
        Assert.Equal((900, 1_200), (Math.Round(layout.Stretches[0].From, 3), Math.Round(layout.Stretches[0].To, 3)));
        Assert.Equal(5, layout.Stretches.Count);

        // Alles overgeslagen: dan is er niets meer te tonen.
        while (progress.Current is not null)
        {
            progress.Skip(TimeSpan.FromMinutes(7), 1_000);
        }

        Assert.Empty(IntervalLayout.For(progress, TimeSpan.FromMinutes(7), 1_000, 1_000, 5_000, Paces).Stretches);
    }

    [Fact]
    public void Pace_comes_from_the_latest_ordinary_runs()
    {
        Assert.Equal((new TimeSpan(0, 6, 30), new TimeSpan(0, 5, 31)), (PaceGuess.Default.Easy, PaceGuess.Default.Fast));
        Assert.Equal(PaceGuess.Default, PaceGuess.From([]));
        Assert.Equal(PaceGuess.Default, PaceGuess.From([Run(1, 5, ActivityType.Race), Run(2, 4, ActivityType.Interval), Run(3, 9, meters: 500)]));

        // Tien van de laatste tijd op 6:00; de snelle van vroeger tellen niet meer mee, een uitschieter ook niet.
        var runs = Enumerable.Range(1, 9).Select(day => Run(day, 6)).Append(Run(10, 12)).Concat(Enumerable.Range(20, 30).Select(day => Run(day, 4)));
        var guess = PaceGuess.From(runs.Reverse());

        Assert.Equal(TimeSpan.FromMinutes(6), guess.Easy);
        Assert.Equal(TimeSpan.FromMinutes(5.1), guess.Fast);

        static Activity Run(int daysAgo, double minutesPerKilometer, ActivityType type = ActivityType.Easy, double meters = 5_000) => new()
        {
            Id = Guid.NewGuid(),
            Title = "Loop",
            StartedAt = new DateTimeOffset(2026, 12, 25, 9, 0, 0, TimeSpan.Zero).AddDays(-daysAgo),
            DistanceMeters = meters,
            Duration = TimeSpan.FromMinutes(minutesPerKilometer * meters / 1000),
            Type = type,
        };
    }

    [Fact]
    public void Chosen_paces_are_stored_and_older_settings_still_open()
    {
        var type = RunnersJsonContext.Default.AppSettings;
        var settings = new AppSettings { ShowMapTiles = true, Paces = new(TimeSpan.FromMinutes(5), TimeSpan.FromMinutes(4)) };

        Assert.Equal(settings, JsonSerializer.Deserialize(JsonSerializer.Serialize(settings, type), type));
        Assert.Equal(new AppSettings { ShowMapTiles = true }, JsonSerializer.Deserialize("""{"showMapTiles":true}""", type));
    }

    [Fact]
    public void Part_of_a_track_starts_and_ends_exactly_where_asked()
    {
        var track = new Track(TestTracks.Straight(1_000, 300));

        var part = new Track(track.Between(255, 610));

        Assert.Equal(355, part.DistanceMeters, 0.5);
        Assert.Equal(0, Geo.Distance(track.PointAt(255), part.Points[0]), 0.01);
        Assert.Equal(0, Geo.Distance(track.PointAt(610), part.Points[^1]), 0.01);
        Assert.Equal(track.DistanceMeters, new Track(track.Between(0, 5_000)).DistanceMeters, 0.5);
    }
}
