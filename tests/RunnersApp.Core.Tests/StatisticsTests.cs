using RunnersApp.Core.Activities;
using RunnersApp.Core.Tracks;

namespace RunnersApp.Core.Tests;

public class StatisticsTests
{
    private static readonly DateOnly Today = new(2026, 12, 25);

    private static Activity Run(DateOnly date, double km, double minutes) => ActivityFactory.Manual(
        "Loop",
        new DateTimeOffset(date.ToDateTime(new TimeOnly(23, 30)), TimeSpan.FromHours(1)),
        km * 1000,
        TimeSpan.FromMinutes(minutes),
        ActivityType.Easy);

    [Fact]
    public void Weeks_start_on_monday_and_include_empty_ones()
    {
        var weeks = Statistics.ByPeriod(
            [Run(new(2026, 12, 21), 5, 30), Run(new(2026, 12, 20), 8, 48), Run(new(2026, 12, 14), 4, 24)],
            PeriodKind.Week,
            3,
            Today);

        Assert.Equal([new(2026, 12, 7), new(2026, 12, 14), new DateOnly(2026, 12, 21)], weeks.Select(w => w.Start));
        Assert.Equal([0, 12_000, 5_000], weeks.Select(w => w.DistanceMeters));
        Assert.Equal(TimeSpan.FromMinutes(6), weeks[1].Pace);
        Assert.Null(weeks[0].Pace);
    }

    [Fact]
    public void Months_cross_the_year_boundary()
    {
        var months = Statistics.ByPeriod([Run(new(2025, 12, 31), 10, 60)], PeriodKind.Month, 2, new DateOnly(2026, 1, 5));

        Assert.Equal([1, 0], months.Select(m => m.Count));
    }

    [Theory]
    [InlineData(new[] { 21, 14, 7 }, 3)]
    [InlineData(new[] { 14, 7 }, 2)]
    [InlineData(new[] { 21, 7 }, 1)]
    [InlineData(new[] { 7 }, 0)]
    public void Streak_survives_the_current_week_without_a_run(int[] days, int expected) =>
        Assert.Equal(expected, Statistics.WeekStreak(days.Select(d => Run(new(2026, 12, d), 5, 30)), Today));

    [Fact]
    public void Record_is_the_fastest_time_and_the_oldest_on_a_tie()
    {
        var first = Run(new(2026, 1, 1), 10, 50);
        var same = Run(new(2026, 6, 1), 10.1, 50);
        var slower = Run(new(2026, 7, 1), 10, 55);

        var record = Assert.Single(Statistics.Records([slower, same, first]));

        Assert.Equal("10 km", record.Distance.Name);
        Assert.Equal(first.Id, record.Activity.Id);
    }

    [Fact]
    public void Manual_run_only_counts_for_the_distance_actually_run()
    {
        Assert.Empty(Run(Today, 12, 60).BestEfforts);
        Assert.Empty(Run(Today, 9.9, 60).BestEfforts);
        Assert.Equal("hm", Assert.Single(Run(Today, 21.1, 110).BestEfforts).DistanceKey);
    }

    [Fact]
    public void Week_is_compared_with_the_same_days_of_last_week()
    {
        Activity[] runs = [Run(new(2026, 12, 22), 6, 36), Run(new(2026, 12, 15), 5, 30), Run(new(2026, 12, 19), 10, 60)];

        // 25 december is een vrijdag; de loop van zaterdag telt vorige week nog niet mee.
        var week = WeekOverview.For(runs, Today, 20_000);

        Assert.Equal((6_000, 15_000, 5_000), (week.Current.DistanceMeters, week.Previous.DistanceMeters, week.PreviousSoFar.DistanceMeters));
        Assert.Equal((0.3, 14_000), (week.Progress, week.LeftMeters));

        var done = WeekOverview.For(runs, Today, 5_000);
        Assert.Equal((1, 0), (done.Progress, done.LeftMeters));
        Assert.Null(WeekOverview.For(runs, Today, null).Progress);
    }

    [Fact]
    public void Prediction_uses_the_best_recent_time()
    {
        Activity[] runs = [Run(new(2026, 11, 1), 5, 25), Run(new(2026, 10, 1), 10, 60), Run(new(2026, 3, 1), 10, 45)];

        var predictions = RacePrediction.For(runs, Today);

        // De 45 minuten van maart is te lang geleden; de 5 km is beter dan de 10 km van oktober.
        // Voor een marathon zegt 5 km te weinig, 10 km nog net genoeg.
        Assert.Equal(["5k", "10k", "hm", "m"], predictions.Select(p => p.Distance.Key));
        Assert.Equal(["5k", "5k", "5k", "10k"], predictions.Select(p => p.From.Key));
        Assert.Equal(25, predictions[0].Time.TotalMinutes, 0.01);
        Assert.Equal(52.12, predictions[1].Time.TotalMinutes, 0.01);
        Assert.Equal(115.02, predictions[2].Time.TotalMinutes, 0.1);
        Assert.Empty(RacePrediction.For([], Today));
    }

    [Fact]
    public void Shoes_count_their_own_runs()
    {
        var shoe = new Shoe { Id = Guid.CreateVersion7(), Name = "Blauw", StartMeters = 620_000 };
        var other = new Shoe { Id = Guid.CreateVersion7(), Name = "Rood" };
        Activity[] runs = [Run(new(2026, 12, 1), 12, 70) with { ShoeId = shoe.Id }, Run(new(2026, 12, 8), 5, 30) with { ShoeId = other.Id }, Run(new(2026, 12, 9), 5, 30)];

        var use = shoe.Use(runs);

        Assert.Equal((632_000, 1, true, false), (use.Meters, use.Runs, use.IsAlmostWorn, use.IsWorn));
        Assert.True((shoe with { LimitMeters = 600_000 }).Use(runs).IsWorn);
        Assert.False(other.Use(runs).IsAlmostWorn);

        // Bij de laatste loop zijn geen schoenen ingevuld; die daarvoor geldt dan. Bij een enkel paar is de keuze duidelijk.
        Assert.Equal(other.Id, Shoe.Latest(runs, [shoe, other]));
        Assert.Equal(shoe.Id, Shoe.Latest(runs, [shoe, other with { IsRetired = true }]));
        Assert.Equal(shoe.Id, Shoe.Latest([], [shoe]));
        Assert.Null(Shoe.Latest([], [shoe, other]));
        Assert.Null(Shoe.Latest(runs, [shoe with { IsRetired = true }]));
    }

    [Fact]
    public void Imported_run_gets_the_local_date()
    {
        var zone = TimeZoneInfo.CreateCustomTimeZone("test", TimeSpan.FromHours(1), "test", "test");
        var track = new Track(TestTracks.Straight(1_000, 300, start: new DateTimeOffset(2026, 12, 24, 23, 30, 0, TimeSpan.Zero)));

        var activity = ActivityFactory.FromTrack(track, "Kerstloop", ActivityType.Easy, ActivitySource.Gpx, zone);

        Assert.Equal(new DateOnly(2026, 12, 25), activity.Date);
        Assert.Equal(300, activity.Pace!.Value.TotalSeconds, 1.0);
    }
}
