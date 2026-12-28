using System.Text.Json;
using RunnersApp.Core.Intervals;
using RunnersApp.Core.Storage;
using RunnersApp.Core.Tracks;

namespace RunnersApp.Core.Tests;

public class IntervalTests
{
    private static readonly IntervalPlan Plan = new()
    {
        Id = Guid.CreateVersion7(),
        Name = "Tempo's",
        WarmUp = TimeSpan.FromMinutes(10),
        Repeats = 2,
        Blocks = [new(BlockKind.Fast, Seconds(60), Pace: Seconds(270)), new(BlockKind.Recovery, Seconds(90))],
        CoolDown = TimeSpan.FromMinutes(5),
    };

    private static readonly IntervalPlan Track400 = Plan with
    {
        WarmUp = null,
        CoolDown = null,
        Blocks = [new(BlockKind.Fast, Meters: 400), new(BlockKind.Recovery, Seconds(90))],
    };

    /// <summary>2 series van 2 x (tempo 1:00, herstel 0:30) en dan 3:00 herstel.</summary>
    private static readonly IntervalPlan Grouped = Plan with
    {
        Blocks = [],
        Groups =
        [
            new(2, [new(BlockKind.Fast, Seconds(60)), new(BlockKind.Recovery, Seconds(30))]),
            new(1, [new(BlockKind.Recovery, Seconds(180))]),
        ],
    };

    [Fact]
    public void Groups_repeat_on_their_own_and_together_as_a_series()
    {
        var steps = Grouped.Steps();

        Assert.Equal([600, 60, 30, 60, 30, 180, 60, 30, 60, 30, 180, 300], steps.Select(s => s.Block.Duration!.Value.TotalSeconds));
        Assert.Equal([0, 1, 1, 2, 2, 1, 1, 1, 2, 2, 1, 0], steps.Select(s => s.Round));
        Assert.Equal([0, 1, 1, 1, 1, 2, 1, 1, 1, 1, 2, 0], steps.Select(s => s.Group));
        Assert.Equal([0, 1, 1, 1, 1, 1, 2, 2, 2, 2, 2, 0], steps.Select(s => s.Series));
        Assert.Equal(Seconds(1_620), Grouped.TotalTime);
        Assert.True(WhistleTrack.Supports(Grouped));
        Assert.Equal(steps.Count + 1, WhistleTrack.For(Grouped).Cues.Count);
    }

    [Fact]
    public void Runner_sees_where_a_block_is_in_the_plan()
    {
        Assert.Equal(
            [null, "Ronde 1 van 2", "Ronde 1 van 2", "Ronde 2 van 2", "Ronde 2 van 2", null],
            Plan.Steps().Select(Plan.Place));
        Assert.Null((Plan with { Repeats = 1 }).Place(Plan.Steps()[1]));

        string?[] series = ["groep 1 van 2 · ronde 1 van 2", "groep 1 van 2 · ronde 1 van 2", "groep 1 van 2 · ronde 2 van 2", "groep 1 van 2 · ronde 2 van 2", "groep 2 van 2"];
        Assert.Equal(
            [null, .. series.Select(s => $"Serie 1 van 2 · {s}"), .. series.Select(s => $"Serie 2 van 2 · {s}"), null],
            Grouped.Steps().Select(Grouped.Place));
        var once = Grouped with { Repeats = 1 };
        Assert.Equal("Groep 1 van 2 · ronde 1 van 2", once.Place(once.Steps()[1]));
    }

    [Fact]
    public void Groups_are_described_in_one_line()
    {
        Assert.Equal("warming-up 10:00 · 2 × (2 × (tempo 1:00, herstel 0:30), herstel 3:00) · cooling-down 5:00", Grouped.Describe());
        Assert.Equal("warming-up 10:00 · 2 × (tempo 1:00, herstel 0:30) · herstel 3:00 · cooling-down 5:00", (Grouped with { Repeats = 1 }).Describe());
    }

    [Fact]
    public void Only_sensible_groups_are_accepted()
    {
        var group = Grouped.Groups![0];
        Assert.True(Grouped.IsValid);
        Assert.False((Grouped with { Groups = [group] }).IsValid);
        Assert.False((Grouped with { Groups = [group, null!] }).IsValid);
        Assert.False((Grouped with { Groups = [group, new(0, group.Blocks)] }).IsValid);
        Assert.False((Grouped with { Groups = [group, new(1, [])] }).IsValid);
        Assert.False((Grouped with { Groups = [group, new(1, null!)] }).IsValid);
        Assert.False((Grouped with { Blocks = Plan.Blocks }).IsValid);
        Assert.False((Grouped with { Groups = [.. Enumerable.Repeat(group, IntervalPlan.MaxGroups + 1)] }).IsValid);

        // 99 series van 99 rondes: een link van een ander mag de app niet laten vastlopen.
        Assert.True((Grouped with { Repeats = 1, Groups = [new(99, group.Blocks), new(99, group.Blocks)] }).IsValid);
        Assert.False((Grouped with { Repeats = 99, Groups = [new(99, group.Blocks), new(99, group.Blocks)] }).IsValid);
    }

    [Fact]
    public void Schedules_from_before_groups_still_open_and_groups_survive_saving()
    {
        var old = """[{"id":"0193e1a0-0000-7000-8000-000000000000","name":"Baan","warmUp":"00:10:00","repeats":6,"blocks":[{"kind":"Fast","meters":400},{"kind":"Recovery","duration":"00:01:30"}]}]""";
        var plan = Assert.Single(JsonSerializer.Deserialize(old, RunnersJsonContext.Default.IntervalPlanArray)!);
        Assert.True(plan.IsValid);
        Assert.Equal("warming-up 10:00 · 6 × (tempo 400 m, herstel 1:30)", plan.Describe());
        Assert.Equal(old, JsonSerializer.Serialize([plan], RunnersJsonContext.Default.IntervalPlanArray));

        var restored = Assert.Single(JsonSerializer.Deserialize(JsonSerializer.Serialize([Grouped], RunnersJsonContext.Default.IntervalPlanArray), RunnersJsonContext.Default.IntervalPlanArray)!);
        Assert.True(restored.IsValid);
        Assert.Equal(Grouped.Steps(), restored.Steps());
    }

    [Fact]
    public void Plan_becomes_steps_in_running_order()
    {
        Assert.Equal(
            [(BlockKind.WarmUp, 0), (BlockKind.Fast, 1), (BlockKind.Recovery, 1), (BlockKind.Fast, 2), (BlockKind.Recovery, 2), (BlockKind.CoolDown, 0)],
            Plan.Steps().Select(s => (s.Block.Kind, s.Round)));
        Assert.Equal(TimeSpan.FromMinutes(20), Plan.TotalTime);
        Assert.Null(Track400.TotalTime);
    }

    [Fact]
    public void Plan_is_described_in_one_line()
    {
        Assert.Equal("warming-up 10:00 · 2 × (tempo 1:00 op 4:30 /km, herstel 1:30) · cooling-down 5:00", Plan.Describe());
        Assert.Equal("tempo 400 m, herstel 1:30", (Track400 with { Repeats = 1 }).Describe());
    }

    [Fact]
    public void Timed_blocks_change_on_time_and_do_not_drift()
    {
        var progress = new IntervalProgress(Plan);

        Assert.False(progress.Advance(Seconds(599.9), 1_600));
        Assert.Equal(Seconds(0.1), progress.TimeLeft(Seconds(599.9)));

        // Een halve seconde te laat gemerkt: het tempoblok eindigt toch op 11:00.
        Assert.True(progress.Advance(Seconds(600.5), 1_602));
        Assert.Equal(BlockKind.Fast, progress.Current!.Block.Kind);
        Assert.Equal(Seconds(59.5), progress.TimeLeft(Seconds(600.5)));
        Assert.False(progress.Advance(Seconds(659.9), 1_800));
        Assert.True(progress.Advance(Seconds(660), 1_802));
        Assert.Equal(BlockKind.Recovery, progress.Current!.Block.Kind);
        Assert.Null(progress.MetersLeft(1_802));
    }

    [Fact]
    public void Distance_blocks_change_on_distance_and_carry_the_overshoot()
    {
        var progress = new IntervalProgress(Track400);

        Assert.False(progress.Advance(Seconds(100), 399));
        Assert.Equal(1, progress.MetersLeft(399)!.Value, 0.001);
        Assert.Null(progress.TimeLeft(Seconds(100)));
        Assert.Equal(Seconds(250), progress.Pace(Seconds(100), 400));

        Assert.True(progress.Advance(Seconds(101), 404));
        Assert.Equal(Seconds(90), progress.TimeLeft(Seconds(101)));
        Assert.Null(progress.Pace(Seconds(102), 408));
        Assert.True(progress.Advance(Seconds(191), 600));
        Assert.Equal((BlockKind.Fast, 2), (progress.Current!.Block.Kind, progress.Current.Round));
        Assert.Equal(400, progress.MetersLeft(600));
    }

    [Fact]
    public void Missed_blocks_are_caught_up_and_the_plan_ends()
    {
        var progress = new IntervalProgress(Plan);

        Assert.True(progress.Advance(Seconds(600 + 60 + 90 + 10), 2_500));
        Assert.Equal((BlockKind.Fast, 2), (progress.Current!.Block.Kind, progress.Current.Round));
        Assert.Equal(Seconds(50), progress.TimeLeft(Seconds(760)));

        Assert.True(progress.Advance(TimeSpan.FromMinutes(20), 4_000));
        Assert.Null(progress.Current);
        Assert.Null(progress.TimeLeft(TimeSpan.FromMinutes(20)));
        Assert.False(progress.Advance(TimeSpan.FromMinutes(30), 6_000));
    }

    [Fact]
    public void Every_block_keeps_its_result()
    {
        var progress = new IntervalProgress(Plan);
        progress.Advance(Seconds(600.5), 1_602);
        progress.Advance(Seconds(660.2), 1_822);

        // Het herstel is pas net begonnen en telt nog niet mee.
        Assert.Equal(2, progress.Results(Seconds(662), 1_825).Count);

        progress.Skip(Seconds(690), 1_880);
        var results = progress.Results(Seconds(720), 2_000);

        Assert.Equal([BlockKind.WarmUp, BlockKind.Fast, BlockKind.Recovery, BlockKind.Fast], results.Select(r => r.Kind));
        Assert.Equal([600, 60, 30, 30], results.Select(r => r.Duration.TotalSeconds));
        Assert.Equal([1_602, 220, 58, 120], results.Select(r => r.Meters));
        Assert.Equal(Seconds(270), results[1].Target);
        Assert.Equal(272.7, results[1].Pace!.Value.TotalSeconds, 0.1);
        Assert.Null(results[0].Target);

        // Na een herstart gaat het verder waar het was.
        Assert.Equal(results, new IntervalProgress(progress.State).Results(Seconds(720), 2_000));
    }

    [Fact]
    public void Blocks_on_distance_get_their_own_length_as_result()
    {
        var progress = new IntervalProgress(Track400);
        progress.Advance(Seconds(101), 404);

        var result = Assert.Single(progress.State.Results!);
        Assert.Equal((400, Seconds(101)), (result.Meters, result.Duration));
    }

    [Fact]
    public void Examples_are_usable_schedules()
    {
        Assert.All(PlanTemplate.All, t => Assert.True(t.Plan.IsValid, t.Key));
        Assert.Equal(PlanTemplate.All.Count, PlanTemplate.All.Select(t => t.Key).Distinct().Count());
        Assert.Equal("400", PlanTemplate.Find("400")!.Key);
        Assert.Null(PlanTemplate.Find("bestaat niet"));
    }

    [Fact]
    public void Skipping_starts_the_next_block_now()
    {
        var progress = new IntervalProgress(Track400 with { Repeats = 1 });

        // Zonder GPS blijft de afstand nul: een blok op afstand eindigt dan alleen met de knop.
        Assert.False(progress.Advance(Seconds(3_000), 0));
        progress.Skip(Seconds(95), 0);
        Assert.Equal(BlockKind.Recovery, progress.Current!.Block.Kind);
        Assert.Equal(Seconds(90), progress.TimeLeft(Seconds(95)));

        progress.Skip(Seconds(100), 0);
        Assert.Null(progress.Current);
        progress.Skip(Seconds(101), 0);
        Assert.Equal(2, progress.State.Index);
    }

    [Fact]
    public void Schedule_without_gps_has_an_empty_track_in_its_draft()
    {
        var track = TrackCodec.Encode(new RunRecorder().ToTrack());

        var restored = RunRecorder.Restore(TrackCodec.Decode(track), Seconds(95));

        Assert.Equal((0, 0d, Seconds(95)), (restored.PointCount, restored.DistanceMeters, restored.ActiveTime(TestTracks.Start)));
    }

    [Fact]
    public void Progress_survives_in_the_draft_of_a_recording()
    {
        var progress = new IntervalProgress(Plan);
        progress.Advance(Seconds(630), 1_700);
        var json = JsonSerializer.Serialize(
            new RecordingDraft("", Seconds(630), TestTracks.Start, progress.State), RunnersJsonContext.Default.RecordingDraft);

        var restored = new IntervalProgress(JsonSerializer.Deserialize(json, RunnersJsonContext.Default.RecordingDraft)!.Intervals!);

        Assert.Equal(progress.Current, restored.Current);
        Assert.Equal(Seconds(30), restored.TimeLeft(Seconds(630)));

        // Een concept van voor deze functie heeft geen schema.
        var old = """{"track":"","active":"00:10:30","savedAt":"2026-12-20T09:00:00+00:00"}""";
        var draft = JsonSerializer.Deserialize(old, RunnersJsonContext.Default.RecordingDraft)!;
        Assert.Null(draft.Intervals);
        Assert.False(draft.ScheduleOnly);
    }

    [Theory]
    [InlineData(null, null, false)]
    [InlineData(60d, 400d, false)]
    [InlineData(4d, null, false)]
    [InlineData(5d, null, true)]
    [InlineData(null, 49d, false)]
    [InlineData(null, 50d, true)]
    public void Block_has_exactly_one_usable_length(double? seconds, double? meters, bool valid)
    {
        var block = new IntervalBlock(BlockKind.Fast, seconds is { } s ? Seconds(s) : null, meters);

        Assert.Equal(valid, block.IsValid);
        Assert.Equal(valid, (Plan with { Blocks = [block] }).IsValid);
    }

    [Theory]
    [InlineData(BlockKind.Fast, 1, 0.80)]
    [InlineData(BlockKind.Recovery, 2, 0.57)]
    [InlineData(null, 3, 1.50)]
    public void Whistle_is_high_loud_and_countable(BlockKind? kind, int blasts, double seconds)
    {
        var samples = Whistle.For(kind is { } k ? new IntervalStep(new IntervalBlock(k), 1) : null);

        Assert.Equal(seconds, (double)samples.Length / Whistle.SampleRate, 0.01);
        Assert.InRange(samples.Max(Math.Abs), 0.7f, 1f);

        // Stukken geluid tussen minstens 0,1 seconde stilte.
        var loud = samples.Index().Where(s => Math.Abs(s.Item) > 0.02).Select(s => s.Index).ToList();
        Assert.Equal(blasts, 1 + loud.Zip(loud.Skip(1), (a, b) => b - a).Count(gap => gap > Whistle.SampleRate / 10));

        // Nuldoorgangen per seconde geven de toonhoogte: rond 3 kHz hoort een mens het best.
        var crossings = loud.Zip(loud.Skip(1), (a, b) => samples[a] * samples[b] < 0 ? 1 : 0).Sum();
        var length = seconds - ((blasts - 1) * 0.13);
        Assert.InRange(crossings / 2 / length, 2_300, 3_600);
    }

    [Fact]
    public void Locked_screen_track_has_every_whistle_at_its_moment()
    {
        var track = WhistleTrack.For(Plan);
        byte[] data = [.. track.Cues.SelectMany(c => (byte[])[.. c.Sound, .. Enumerable.Range(0, c.QuietBytes).Select(i => WhistleTrack.Quiet[i % WhistleTrack.Quiet.Length])])];
        var samples = Enumerable.Range(0, data.Length / 2).Select(i => BitConverter.ToInt16(data, i * 2) / 32768d).ToArray();

        // Begin van elk signaal: geluid na minstens twee seconden stilte.
        var starts = new List<double>();
        var last = double.NegativeInfinity;
        for (var i = 0; i < samples.Length; i++)
        {
            if (Math.Abs(samples[i]) > 0.05)
            {
                var second = (double)i / WhistleTrack.SampleRate;
                if (second - last > 2)
                {
                    starts.Add(second);
                }

                last = second;
            }
        }

        double[] expected = [0, 600, 660, 750, 810, 900, 1200];
        Assert.Equal(expected.Length, starts.Count);
        Assert.All(expected.Zip(starts), pair => Assert.Equal(pair.First, pair.Second, 0.02));
        Assert.Equal(data.Length, BitConverter.ToInt32(track.Header, 40));
        Assert.Equal(data.Length + 36, BitConverter.ToInt32(track.Header, 4));
        Assert.Equal(1_202.5, (double)samples.Length / WhistleTrack.SampleRate, 0.02);
    }

    [Fact]
    public void Quiet_part_is_inaudible_but_not_digital_silence()
    {
        var samples = Enumerable.Range(0, WhistleTrack.Quiet.Length / 2).Select(i => BitConverter.ToInt16(WhistleTrack.Quiet, i * 2) / 32768d).ToArray();

        var decibel = 20 * Math.Log10(Math.Sqrt(samples.Average(s => s * s)));

        Assert.InRange(decibel, -65, -55);
        Assert.Equal(0, samples[0]);
        Assert.Equal(samples[1], samples[0] - samples[^1], 0.0001);
    }

    [Fact]
    public void Locked_screen_needs_timed_blocks_and_a_sane_length()
    {
        Assert.True(WhistleTrack.Supports(Plan));
        Assert.False(WhistleTrack.Supports(Track400));
        Assert.False(WhistleTrack.Supports(Plan with { WarmUp = TimeSpan.FromHours(3) }));
        Assert.Throws<ArgumentException>(() => WhistleTrack.For(Track400));
    }

    [Fact]
    public void Position_in_the_plan_follows_skipped_blocks()
    {
        var progress = new IntervalProgress(Plan);
        Assert.Equal(Seconds(42), progress.Position(Seconds(42)));

        // Warming-up na 100 seconden afgebroken: het spoor moet naar 10:00.
        progress.Skip(Seconds(100), 0);
        Assert.Equal(Seconds(600), progress.Position(Seconds(100)));
        Assert.Equal(Seconds(615), progress.Position(Seconds(115)));
        progress.Advance(Seconds(160), 0);
        Assert.Equal(Seconds(661), progress.Position(Seconds(161)));

        progress.Advance(Seconds(100 + 600), 0);
        Assert.Null(progress.Current);
        Assert.Equal(Seconds(1_200), progress.Position(Seconds(700)));
    }

    private static TimeSpan Seconds(double seconds) => TimeSpan.FromSeconds(seconds);
}
