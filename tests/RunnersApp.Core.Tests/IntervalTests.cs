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
