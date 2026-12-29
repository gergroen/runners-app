using RunnersApp.Core.Tracks;

namespace RunnersApp.Core.Tests;

public class RunRecorderTests
{
    private static readonly DateTimeOffset Start = TestTracks.Start;

    private static bool AddAt(RunRecorder recorder, double meters, double seconds, double accuracy = 8, double? elevation = 1, double? speed = null) =>
        recorder.Add(
            new GpsFix(52 + (meters / TestTracks.MetersPerDegree), 4.3, accuracy, elevation, speed, Start.AddSeconds(seconds)),
            Start.AddSeconds(seconds));

    /// <summary>Loopt en staat stil, met elke seconde een meting die een beetje zwerft.</summary>
    private static double Run(RunRecorder recorder, double meters, int from, int seconds, double pace, bool withSpeed)
    {
        for (var second = from + 1; second <= from + seconds; second++)
        {
            meters += pace;
            AddAt(recorder, meters + (1.5 * Math.Sin(second * 0.9)), second, accuracy: 5, speed: withSpeed ? pace : null);
        }

        return meters;
    }

    [Fact]
    public void Rejects_noise_jumps_and_poor_accuracy()
    {
        var recorder = new RunRecorder();
        Assert.False(AddAt(recorder, 0, 0));

        recorder.Start(Start);

        Assert.True(AddAt(recorder, 0, 0));
        Assert.False(AddAt(recorder, 1, 1));
        Assert.False(AddAt(recorder, 500, 2));
        Assert.False(AddAt(recorder, 12, 4, accuracy: 80));
        Assert.True(AddAt(recorder, 12, 4));
        Assert.Equal(12, recorder.DistanceMeters, 0.01);
        Assert.Equal(2, recorder.PointCount);
    }

    [Fact]
    public void Poorer_reception_asks_for_a_longer_step()
    {
        var recorder = new RunRecorder();
        recorder.Start(Start);

        Assert.True(AddAt(recorder, 0, 0));
        Assert.False(AddAt(recorder, 12, 4, accuracy: 14));
        Assert.True(AddAt(recorder, 12, 5, accuracy: 8));
    }

    [Fact]
    public void Walking_during_a_pause_adds_no_distance_or_time()
    {
        var recorder = new RunRecorder();
        recorder.Start(Start);
        AddAt(recorder, 0, 0);
        AddAt(recorder, 30, 10);
        recorder.Pause(Start.AddSeconds(10));
        Assert.False(AddAt(recorder, 60, 60));
        recorder.Start(Start.AddSeconds(100));
        AddAt(recorder, 200, 101);
        AddAt(recorder, 230, 111);

        Assert.Equal(60, recorder.DistanceMeters, 0.01);
        Assert.Equal(TimeSpan.FromSeconds(21), recorder.ActiveTime(Start.AddSeconds(111)));
        Assert.Equal(60, recorder.ToTrack().DistanceMeters, 0.01);
        Assert.Equal(20, recorder.ToTrack().MovingTime.TotalSeconds, 0.01);
    }

    [Fact]
    public void The_last_bit_before_a_pause_counts()
    {
        var recorder = new RunRecorder();
        recorder.Start(Start);
        AddAt(recorder, 0, 0);
        AddAt(recorder, 10, 3);
        Assert.False(AddAt(recorder, 14, 4));

        recorder.Pause(Start.AddSeconds(5));

        Assert.Equal(14, recorder.DistanceMeters, 0.01);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Standing_still_adds_no_distance_and_the_clock_runs_on(bool withSpeed)
    {
        var recorder = new RunRecorder();
        recorder.Start(Start);
        AddAt(recorder, 0, 0);
        var meters = Run(recorder, 0, 0, 60, 3, withSpeed);
        Run(recorder, meters, 60, 20, 0, withSpeed);
        var before = recorder.DistanceMeters;

        Run(recorder, meters, 80, 120, 0, withSpeed);

        Assert.Equal(before, recorder.DistanceMeters);
        Assert.Equal(180, before, 12.0);
        Assert.False(recorder.IsAutoPaused);
        Assert.Null(recorder.CurrentPace(Start.AddSeconds(200)));
        Assert.Equal(TimeSpan.FromSeconds(200), recorder.ActiveTime(Start.AddSeconds(200)));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Auto_pause_stops_the_clock_only_while_standing_still(bool withSpeed)
    {
        var recorder = new RunRecorder { AutoPause = true };
        recorder.Start(Start);
        AddAt(recorder, 0, 0);
        var meters = Run(recorder, 0, 0, 60, 3, withSpeed);
        Assert.False(recorder.IsAutoPaused);

        Run(recorder, meters, 60, 60, 0, withSpeed);
        Assert.True(recorder.IsAutoPaused);
        Assert.Equal(RecorderState.Running, recorder.State);
        Assert.Equal(60, recorder.ActiveTime(Start.AddSeconds(120)).TotalSeconds, 5.0);

        Run(recorder, meters, 120, 60, 3, withSpeed);
        Assert.False(recorder.IsAutoPaused);
        Assert.Equal(120, recorder.ActiveTime(Start.AddSeconds(180)).TotalSeconds, 6.0);
        Assert.Equal(360, recorder.DistanceMeters, 20.0);

        recorder.Pause(Start.AddSeconds(180));
        Assert.False(recorder.IsAutoPaused);
        Assert.Equal(120, recorder.ActiveTime(Start.AddSeconds(500)).TotalSeconds, 6.0);
    }

    [Fact]
    public void A_phone_that_always_reports_speed_zero_does_not_stop_the_run()
    {
        var recorder = new RunRecorder { AutoPause = true };
        recorder.Start(Start);
        for (var second = 0; second <= 120; second++)
        {
            AddAt(recorder, second * 3, second, accuracy: 5, speed: 0);
        }

        Assert.False(recorder.IsAutoPaused);
        Assert.Equal(120, recorder.ActiveTime(Start.AddSeconds(120)).TotalSeconds, 6.0);
    }

    [Fact]
    public void Current_pace_follows_the_last_half_minute()
    {
        var recorder = new RunRecorder();
        recorder.Start(Start);
        AddAt(recorder, 0, 0, speed: 3);
        var meters = Run(recorder, 0, 0, 5, 3, withSpeed: true);
        Assert.Null(recorder.CurrentPace(Start.AddSeconds(5)));

        meters = Run(recorder, meters, 5, 55, 3, withSpeed: true);
        Assert.Equal(1000 / 3d, recorder.CurrentPace(Start.AddSeconds(60))!.Value.TotalSeconds, 20.0);

        Run(recorder, meters, 60, 40, 4, withSpeed: true);
        Assert.Equal(250, recorder.CurrentPace(Start.AddSeconds(100))!.Value.TotalSeconds, 15.0);

        // De GPS zwijgt: het oude tempo is dan geen tempo van nu meer.
        Assert.Null(recorder.CurrentPace(Start.AddSeconds(130)));
    }

    [Fact]
    public void Knows_when_each_kilometer_was_full()
    {
        var recorder = new RunRecorder();
        recorder.Start(Start);
        for (var second = 0; second <= 750; second += 5)
        {
            AddAt(recorder, second * 3, second);
        }

        Assert.Equal([333.3, 666.7], recorder.Kilometers.Select(k => Math.Round(k.TotalSeconds, 1)));

        var restored = RunRecorder.Restore(TrackCodec.Decode(TrackCodec.Encode(recorder.ToTrack())), TimeSpan.FromSeconds(750));
        Assert.Equal(2, restored.Kilometers.Count);
        Assert.Equal(666.7, restored.Kilometers[1].TotalSeconds, 1.0);
    }

    [Fact]
    public void Notices_a_stretch_without_gps()
    {
        var recorder = new RunRecorder();
        recorder.Start(Start);
        var meters = Run(recorder, 0, 0, 60, pace: 3, withSpeed: true);

        // Een minuut voor het stoplicht is geen gat, en een tunneltje ook niet.
        meters = Run(recorder, meters, 60, 60, pace: 0, withSpeed: true);
        meters = Run(recorder, meters, 120, 30, pace: 3, withSpeed: true);
        meters = Run(recorder, meters + 60, 170, 30, pace: 3, withSpeed: true);
        Assert.Null(recorder.Missed);

        // De telefoon ging op slot en kwam pas na drie minuten weer uit de zak.
        meters = Run(recorder, meters + 540, 380, 30, pace: 3, withSpeed: true);
        Assert.NotNull(recorder.Missed);
        Assert.InRange(recorder.Missed.Time.TotalSeconds, 180, 186);
        Assert.InRange(recorder.Missed.Meters, 530, 555);
        Assert.InRange(recorder.Missed.NoticedAt, Start.AddSeconds(380), Start.AddSeconds(383));

        // Wat je tijdens een pauze loopt, hoort niet bij de loop en is dus ook niet gemist.
        recorder.Pause(Start.AddSeconds(410));
        var restored = RunRecorder.Restore(recorder.ToTrack(), recorder.ActiveTime(Start.AddSeconds(410)));
        Assert.Equal((recorder.Missed.Time, recorder.Missed.Meters), (restored.Missed?.Time, restored.Missed?.Meters));
        restored.Start(Start.AddSeconds(900));
        Run(restored, meters + 1000, 900, 30, pace: 3, withSpeed: true);
        Assert.Equal(recorder.Missed.Time, restored.Missed?.Time);
    }

    [Fact]
    public void Restored_recording_continues_as_a_new_segment()
    {
        var recorder = new RunRecorder();
        recorder.Start(Start);
        AddAt(recorder, 0, 0, elevation: null);
        AddAt(recorder, 30, 10, elevation: 4);
        var saved = TrackCodec.Encode(recorder.ToTrack());

        var restored = RunRecorder.Restore(TrackCodec.Decode(saved), TimeSpan.FromSeconds(10));
        Assert.Equal(RecorderState.Paused, restored.State);
        restored.Start(Start.AddMinutes(5));
        AddAt(restored, 900, 300);
        AddAt(restored, 930, 310);

        var track = restored.ToTrack();
        Assert.Equal(60, track.DistanceMeters, 0.5);
        Assert.True(track.HasElevation);
    }
}
