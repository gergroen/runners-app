using Microsoft.JSInterop;
using RunnersApp.Core.Activities;
using RunnersApp.Core.Intervals;
using RunnersApp.Core.Routes;
using RunnersApp.Core.Storage;
using RunnersApp.Core.Tracks;

namespace RunnersApp.Web.Services;

/// <summary>De route die de loper tijdens een opname volgt.</summary>
public sealed record FollowedRoute(Guid Id, string Name, RouteFollower Follower);

/// <summary>De lopende opname, of een schema dat zonder opname loopt. Leeft buiten de pagina, zodat je tijdens het lopen kunt rondkijken.</summary>
public sealed class RecordingSession(Device device, RunnersData data, TimeProvider time) : IDisposable
{
    private static readonly TimeSpan DraftInterval = TimeSpan.FromSeconds(15);

    /// <summary>Een grovere meting zegt niet of je nog op de route zit.</summary>
    private const double MaxFollowAccuracyMeters = 50;

    private DotNetObjectReference<RecordingSession>? _self;
    private DateTimeOffset _lastDraft;
    private ITimer? _blockTimer;

    public event Action? Changed;

    public RunRecorder? Recorder { get; private set; }

    /// <summary>Het schema dat meeloopt, als de loper er een koos.</summary>
    public IntervalProgress? Intervals { get; private set; }

    /// <summary>De route om te volgen, als de loper er een koos.</summary>
    public FollowedRoute? Route { get; private set; }

    /// <summary>De laatste plek die de GPS doorgaf.</summary>
    public TrackPoint? Position { get; private set; }

    /// <summary>Alleen het schema met fluitje: geen GPS, en na afloop wordt er niets bewaard.</summary>
    public bool ScheduleOnly { get; private set; }

    /// <summary>Het fluitje speelt als een doorlopend geluid, zodat de telefoon op slot mag.</summary>
    public bool ScreenOff { get; private set; }

    /// <summary>Een schema zonder opname is tot het eind gelopen; er valt niets meer te doen dan sluiten.</summary>
    public bool IsDone => ScheduleOnly && Intervals is { Current: null };

    public string? Problem { get; private set; }

    /// <summary>De browser hield het laatste fluitje tegen.</summary>
    public bool IsMuted { get; private set; }

    public bool IsActive => Recorder is not null;

    public TimeSpan ActiveTime => Recorder?.ActiveTime(time.GetUtcNow()) ?? TimeSpan.Zero;

    private DotNetObjectReference<RecordingSession> Self => _self ??= DotNetObjectReference.Create(this);

    /// <summary>
    /// Zet voor een nieuwe start het geluid klaar waarmee de telefoon op slot mag, of ruimt het op. Dit
    /// moet voor de tik op Start gebeuren: een browser laat geluid alleen vanuit een tik beginnen.
    /// </summary>
    /// <param name="plan">Het schema, of <c>null</c> om met het scherm aan te lopen.</param>
    public async Task PrepareScreenOffAsync(IntervalPlan? plan)
    {
        if (IsActive)
        {
            return;
        }

        ScreenOff = plan is not null;
        if (plan is null)
        {
            await device.UnloadTrackAsync();
        }
        else
        {
            await device.LoadTrackAsync(Self, plan.Name, WhistleTrack.For(plan), TimeSpan.Zero);
        }
    }

    /// <param name="plan">Schema voor een nieuwe opname; bij verdergaan telt het schema dat al loopt.</param>
    /// <param name="scheduleOnly">Loop alleen het schema, zonder GPS en zonder iets te bewaren.</param>
    /// <param name="route">Route om te volgen bij een nieuwe opname.</param>
    public async Task StartAsync(IntervalPlan? plan = null, bool scheduleOnly = false, FollowedRoute? route = null)
    {
        var isNew = Recorder is null;
        if (Recorder is null)
        {
            Recorder = new RunRecorder();
            Intervals = plan is null ? null : new IntervalProgress(plan);
            ScheduleOnly = scheduleOnly && plan is not null;
            Route = ScheduleOnly ? null : route;
        }

        Recorder.Start(time.GetUtcNow());
        Problem = null;
        ScheduleBlockEnd();
        if (ScreenOff)
        {
            await PlayTrackAsync();
        }
        else if (ScheduleOnly)
        {
            await device.KeepAwakeAsync();
        }
        else
        {
            await device.WatchPositionAsync(Self);
        }

        Changed?.Invoke();
        if (isNew)
        {
            // Ook bij de start: dan weet je meteen dat het geluid werkt.
            await WhistleAsync();
        }
    }

    public async Task PauseAsync()
    {
        Recorder?.Pause(time.GetUtcNow());
        ScheduleBlockEnd();
        if (ScreenOff)
        {
            await device.PauseTrackAsync();
        }

        // Eerst bewaren: vanaf hier mag de app elk moment worden weggeveegd.
        await SaveDraftAsync();
        await device.StopWatchingAsync();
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
        if (draft.Intervals is { } intervals)
        {
            Intervals = new IntervalProgress(intervals);
            (ScheduleOnly, ScreenOff) = (draft.ScheduleOnly, draft.ScreenOff);
            if (ScreenOff)
            {
                await device.LoadTrackAsync(Self, Intervals.Plan.Name, WhistleTrack.For(Intervals.Plan), Intervals.Position(ActiveTime));
            }
            else
            {
                await device.EnableSoundAsync();
            }
        }

        if (draft.RouteId is { } id)
        {
            Route = await LoadRouteAsync(id);
            Position = Recorder.PointCount > 0 ? Recorder.Points[^1] : null;
            foreach (var point in Recorder.Points)
            {
                Route?.Follower.Update(point);
            }
        }

        Changed?.Invoke();
        return true;
    }

    /// <returns>De route om te volgen, of <c>null</c> als hij niet (meer) bestaat.</returns>
    public async Task<FollowedRoute?> LoadRouteAsync(Guid id) =>
        await data.GetRouteAsync(id) is { } route && await data.GetTrackAsync(id) is { } track
            ? new FollowedRoute(id, route.Name, new RouteFollower(track))
            : null;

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
        await ResetAsync();
        return activity;
    }

    /// <summary>Gaat meteen door naar het volgende blok, bijvoorbeeld na 400 meter op de baan.</summary>
    public async Task SkipBlockAsync()
    {
        if (Recorder is { State: RecorderState.Running } && Intervals is not null)
        {
            Intervals.Skip(ActiveTime, Recorder.DistanceMeters);
            if (ScreenOff)
            {
                await PlayTrackAsync();
            }

            await StartBlockAsync();
        }
    }

    public async Task DiscardAsync()
    {
        await device.StopWatchingAsync();
        await data.DeleteDraftAsync();
        await ResetAsync();
    }

    [JSInvokable]
    public async Task OnPosition(double latitude, double longitude, double accuracy, double? altitude, double timestamp)
    {
        Problem = null;
        Position = new TrackPoint(latitude, longitude);
        if (accuracy <= MaxFollowAccuracyMeters && Recorder is { State: RecorderState.Running })
        {
            Route?.Follower.Update(Position.Value);
        }

        var added = Recorder?.Add(
            latitude,
            longitude,
            accuracy,
            altitude,
            DateTimeOffset.FromUnixTimeMilliseconds((long)timestamp)) ?? false;
        await AdvanceAsync();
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

    /// <summary>Pauze of verder vanaf het vergrendelscherm, of een telefoontje dat het geluid onderbreekt.</summary>
    [JSInvokable]
    public async Task OnTrackToggled(bool playing)
    {
        if (playing && Recorder is { State: RecorderState.Paused } && !IsDone)
        {
            await StartAsync();
        }
        else if (!playing && Recorder is { State: RecorderState.Running })
        {
            await PauseAsync();
        }
    }

    [JSInvokable]
    public Task OnTrackSkipped() => SkipBlockAsync();

    public void Dispose()
    {
        _blockTimer?.Dispose();
        _self?.Dispose();
    }

    private async Task ResetAsync()
    {
        (Recorder, Intervals, Route, Position) = (null, null, null, null);
        (ScheduleOnly, ScreenOff, Problem, IsMuted) = (false, false, null, false);
        ScheduleBlockEnd();
        await device.DisableSoundAsync();
        await device.UnloadTrackAsync();
        Changed?.Invoke();
    }

    private async Task AdvanceAsync()
    {
        if (Recorder is not { State: RecorderState.Running } || Intervals is null)
        {
            return;
        }

        if (Intervals.Advance(ActiveTime, Recorder.DistanceMeters))
        {
            await StartBlockAsync();
        }
        else
        {
            ScheduleBlockEnd();
        }
    }

    private async Task StartBlockAsync()
    {
        var isDone = IsDone;
        if (isDone)
        {
            Recorder!.Pause(time.GetUtcNow());
        }

        ScheduleBlockEnd();
        Changed?.Invoke();
        await WhistleAsync();
        if (isDone)
        {
            await device.StopWatchingAsync();
            await DeleteDraftAsync();
        }
        else
        {
            // Zo gaat een herstart altijd verder in het blok waar de loper echt is.
            await SaveDraftAsync();
        }
    }

    private async Task DeleteDraftAsync()
    {
        try
        {
            await data.DeleteDraftAsync();
        }
        catch (StorageException e)
        {
            Problem = e.Message;
            Changed?.Invoke();
        }
    }

    /// <summary>Zet de wekker op het einde van een blok op tijd. Een blok op afstand eindigt bij een GPS-meting.</summary>
    private void ScheduleBlockEnd()
    {
        var left = Recorder?.State == RecorderState.Running ? Intervals?.TimeLeft(ActiveTime) : null;
        if (left is null && _blockTimer is null)
        {
            return;
        }

        _blockTimer ??= time.CreateTimer(_ => _ = AdvanceAsync(), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);

        // Een milliseconde erbij: iets te vroeg wakker worden zou een extra ronde kosten.
        _blockTimer.Change(left is { } wait ? wait + TimeSpan.FromMilliseconds(1) : Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
    }

    /// <summary>Speelt het geluid van het schema vanaf het huidige moment.</summary>
    private async Task PlayTrackAsync()
    {
        if (Intervals is not null)
        {
            // Een tweede geluidsbron kan het doorspelen op een vergrendelde telefoon in de weg zitten.
            await device.DisableSoundAsync();
            IsMuted = !await device.PlayTrackAsync(Intervals.Position(ActiveTime));
        }
    }

    private async Task WhistleAsync()
    {
        // Met het scherm op slot zit het fluitje al in het geluid dat speelt.
        if (Intervals is null || ScreenOff)
        {
            return;
        }

        try
        {
            IsMuted = !await device.PlaySoundAsync(Whistle.For(Intervals.Current), Whistle.SampleRate);
        }
        catch (JSException)
        {
            // Geen geluid mag de opname nooit stoppen.
            IsMuted = true;
        }

        Changed?.Invoke();
    }

    private async Task SaveDraftAsync()
    {
        if (Recorder is null || (Recorder.PointCount == 0 && !ScheduleOnly))
        {
            return;
        }

        _lastDraft = time.GetUtcNow();
        try
        {
            await data.SaveDraftAsync(new RecordingDraft(
                TrackCodec.Encode(Recorder.ToTrack()), ActiveTime, time.GetLocalNow(), Intervals?.State, ScheduleOnly, ScreenOff, Route?.Id));
        }
        catch (StorageException e)
        {
            // De opname zelf loopt door in het geheugen; de loper moet wel weten dat er geen vangnet is.
            Problem = e.Message;
        }
    }
}
