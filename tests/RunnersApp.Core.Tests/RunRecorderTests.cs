using RunnersApp.Core.Tracks;

namespace RunnersApp.Core.Tests;

public class RunRecorderTests
{
    private static readonly DateTimeOffset Start = TestTracks.Start;

    private static bool AddAt(RunRecorder recorder, double meters, double seconds, double accuracy = 8, double? elevation = 1) =>
        recorder.Add(52 + (meters / TestTracks.MetersPerDegree), 4.3, accuracy, elevation, Start.AddSeconds(seconds));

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
