using Microsoft.JSInterop;
using RunnersApp.Core.Activities;
using RunnersApp.Core.Tracks;

namespace RunnersApp.Web.Services;

/// <summary>De lopende opname. Leeft buiten de pagina, zodat je tijdens het lopen kunt rondkijken.</summary>
public sealed class RecordingSession(Device device, RunnersData data, TimeProvider time) : IDisposable
{
    private static readonly TimeSpan DraftInterval = TimeSpan.FromSeconds(15);

    private DotNetObjectReference<RecordingSession>? _self;
    private DateTimeOffset _lastDraft;

    public event Action? Changed;

    public RunRecorder? Recorder { get; private set; }

    public string? Problem { get; private set; }

    public bool IsActive => Recorder is not null;

    public TimeSpan ActiveTime => Recorder?.ActiveTime(time.GetUtcNow()) ?? TimeSpan.Zero;

    public async Task StartAsync()
    {
        Recorder ??= new RunRecorder();
        Recorder.Start(time.GetUtcNow());
        Problem = null;
        _self ??= DotNetObjectReference.Create(this);
        await device.WatchPositionAsync(_self);
        Changed?.Invoke();
    }

    public async Task PauseAsync()
    {
        Recorder?.Pause(time.GetUtcNow());
        await device.StopWatchingAsync();
        await SaveDraftAsync();
        Changed?.Invoke();
    }

    /// <summary>Zet een eerder afgebroken opname klaar om verder te gaan of te bewaren.</summary>
    public async Task<bool> RestoreAsync()
    {
        if (IsActive || await data.GetDraftAsync() is not { } draft)
        {
            return false;
        }

        Recorder = RunRecorder.Restore(TrackCodec.Decode(draft.Track), draft.Active);
        Changed?.Invoke();
        return true;
    }

    /// <returns>De bewaarde activiteit, of <c>null</c> als er te weinig is gemeten.</returns>
    public async Task<Activity?> FinishAsync(string title, ActivityType type)
    {
        if (Recorder is null)
        {
            return null;
        }

        await PauseAsync();
        var track = Recorder.ToTrack();
        if (!track.HasTime || track.DistanceMeters < 10)
        {
            return null;
        }

        // De klok van de loper telt: ook tijd waarin de GPS even niets doorgaf.
        var activity = ActivityFactory.FromTrack(track, title, type, ActivitySource.Recorded, TimeZoneInfo.Local) with
        {
            Duration = Recorder.ActiveTime(time.GetUtcNow()),
        };
        await data.SaveRecordingAsync(activity, track);
        Recorder = null;
        Changed?.Invoke();
        return activity;
    }

    public async Task DiscardAsync()
    {
        await device.StopWatchingAsync();
        await data.DeleteDraftAsync();
        Recorder = null;
        Problem = null;
        Changed?.Invoke();
    }

    [JSInvokable]
    public async Task OnPosition(double latitude, double longitude, double accuracy, double? altitude, double timestamp)
    {
        Problem = null;
        var added = Recorder?.Add(
            latitude,
            longitude,
            accuracy,
            altitude,
            DateTimeOffset.FromUnixTimeMilliseconds((long)timestamp)) ?? false;
        Changed?.Invoke();

        if (added && time.GetUtcNow() - _lastDraft > DraftInterval)
        {
            await SaveDraftAsync();
        }
    }

    [JSInvokable]
    public void OnPositionError(int code)
    {
        Problem = code == 1
            ? "De app mag je locatie niet gebruiken. Sta locatie toe in de instellingen van je browser."
            : "Even geen GPS-signaal. De opname loopt door zodra je locatie weer bekend is.";
        Changed?.Invoke();
    }

    public void Dispose() => _self?.Dispose();

    private async Task SaveDraftAsync()
    {
        if (Recorder is not { PointCount: > 0 })
        {
            return;
        }

        _lastDraft = time.GetUtcNow();
        try
        {
            await data.SaveDraftAsync(Recorder.ToTrack(), ActiveTime);
        }
        catch (StorageException e)
        {
            // De opname zelf loopt door in het geheugen; de loper moet wel weten dat er geen vangnet is.
            Problem = e.Message;
        }
    }
}
