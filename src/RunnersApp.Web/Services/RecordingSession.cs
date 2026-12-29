using Microsoft.JSInterop;
using RunnersApp.Core.Activities;
using RunnersApp.Core.Formatting;
using RunnersApp.Core.Intervals;
using RunnersApp.Core.Routes;
using RunnersApp.Core.Sharing;
using RunnersApp.Core.Storage;
using RunnersApp.Core.Tracks;

namespace RunnersApp.Web.Services;

/// <summary>De route die de loper tijdens een opname volgt.</summary>
public sealed record FollowedRoute(Guid Id, string Name, RouteFollower Follower);

/// <summary>Hoe de loper een nieuwe loop begint.</summary>
/// <param name="Plan">Het schema met fluitje.</param>
/// <param name="ScheduleOnly">Loop alleen het schema, zonder GPS en zonder iets te bewaren.</param>
/// <param name="Route">De route om te volgen.</param>
/// <param name="AutoPause">Zet de klok stil als de loper stilstaat. Met een schema telt altijd de klok.</param>
/// <param name="GoalMeters">Hoe ver de loper wil lopen, als er geen route is.</param>
/// <param name="PlannedRunId">De geplande loop die dit is.</param>
public sealed record RunStart(
    IntervalPlan? Plan = null,
    bool ScheduleOnly = false,
    FollowedRoute? Route = null,
    bool AutoPause = false,
    double? GoalMeters = null,
    Guid? PlannedRunId = null);

/// <summary>De lopende opname, of een schema dat zonder opname loopt. Leeft buiten de pagina, zodat je tijdens het lopen kunt rondkijken.</summary>
public sealed class RecordingSession(Device device, RunnersData data, TimeProvider time) : IDisposable
{
    private static readonly TimeSpan DraftInterval = TimeSpan.FromSeconds(15);

    /// <summary>Zo lang staat er onderweg dat de GPS weg was.</summary>
    private static readonly TimeSpan MissedNotice = TimeSpan.FromMinutes(1);

    /// <summary>Een grovere meting zegt niet of je nog op de route zit.</summary>
    private const double MaxFollowAccuracyMeters = 50;

    private DotNetObjectReference<RecordingSession>? _self;
    private DateTimeOffset _lastDraft;
    private ITimer? _blockTimer;
    private Guid? _plannedRunId;

    /// <summary>Zoveel kilometers heeft de stem al genoemd.</summary>
    private int _spokenKilometers;

    public event Action? Changed;

    public RunRecorder? Recorder { get; private set; }

    /// <summary>Het schema dat meeloopt, als de loper er een koos.</summary>
    public IntervalProgress? Intervals { get; private set; }

    /// <summary>De route om te volgen, als de loper er een koos.</summary>
    public FollowedRoute? Route { get; private set; }

    /// <summary>Hoe ver de loper wil lopen, als er geen route is.</summary>
    public double? GoalMeters { get; private set; }

    /// <summary>De groep waarmee de loper loopt. Dan telt de klok: pauzeren en overslaan kan niet.</summary>
    public GroupRun? Group { get; private set; }

    /// <summary>De loper is met de groepsloop gestopt; de opname moet alleen nog worden bewaard.</summary>
    public bool HasLeftGroup { get; private set; }

    /// <summary>Kan de loper nu nog een groep uitnodigen?</summary>
    public bool CanInvite => Group is null && Recorder is { State: RecorderState.Running } && Intervals is { Current: not null } && GroupRun.Supports(Intervals.Plan);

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

    /// <summary>De telefoon wil het scherm niet aanhouden, bijvoorbeeld omdat de batterij bijna leeg is.</summary>
    public bool MayScreenTurnOff { get; private set; }

    /// <summary>Wat er niet gemeten is. Onderweg alleen als het net gebeurd is, daarna weet de loper het wel.</summary>
    public MissedStretch? Missed =>
        Recorder?.Missed is { } missed && (!IsRunning || time.GetUtcNow() - missed.NoticedAt < MissedNotice) ? missed : null;

    public bool IsActive => Recorder is not null;

    /// <summary>De loper is onderweg, dus niet gepauzeerd en niet klaar.</summary>
    public bool IsRunning => Recorder is { State: RecorderState.Running };

    public TimeSpan ActiveTime => Recorder?.ActiveTime(time.GetUtcNow()) ?? TimeSpan.Zero;

    /// <summary>Het tempo van dit moment, of <c>null</c> als dat niet te zeggen is.</summary>
    public TimeSpan? CurrentPace => Recorder?.CurrentPace(time.GetUtcNow());

    private DotNetObjectReference<RecordingSession> Self => _self ??= DotNetObjectReference.Create(this);

    /// <summary>
    /// Zet voor een nieuwe start het geluid klaar waarmee de telefoon op slot mag, of ruimt het op. Dit
    /// moet voor de tik op Start gebeuren: een browser laat geluid alleen vanuit een tik beginnen.
    /// </summary>
    /// <param name="plan">Het schema, of <c>null</c> om met het scherm aan te lopen.</param>
    /// <param name="group">De groep om bij in te haken.</param>
    public async Task PrepareScreenOffAsync(IntervalPlan? plan, GroupRun? group = null)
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
            await device.FollowGroupAsync(group?.StartedAt);
        }
    }

    /// <summary>Haakt in bij een groep die al loopt.</summary>
    /// <param name="group">De groep, met de starttijd op de klok van dit apparaat.</param>
    /// <param name="record">Neem de loop ook op.</param>
    public Task JoinAsync(GroupRun group, bool record)
    {
        Group = group;
        return StartAsync(new RunStart(group.Plan, ScheduleOnly: !record, RouteOf(group)));
    }

    /// <summary>Maakt van het lopende schema een groepsloop.</summary>
    /// <returns>De groep, ook als die er al was; <c>null</c> als het met dit schema niet kan.</returns>
    public async Task<GroupRun?> StartGroupAsync()
    {
        if (CanInvite)
        {
            // Gerekend vanaf waar het schema nu is: de loper kan eerder nog hebben gepauzeerd of een blok overgeslagen.
            await SetGroupAsync(GroupRun.Create(
                time.GetUtcNow() - Intervals!.Position(ActiveTime), Intervals.Plan, Route?.Name, Route?.Follower.Route));
        }

        return Group;
    }

    /// <summary>De uitnodiging is niet verstuurd: de loper loopt gewoon alleen verder.</summary>
    public Task CancelGroupAsync() => SetGroupAsync(null);

    /// <summary>Stopt met de groepsloop. Daarna is de opname nog te bewaren.</summary>
    public async Task LeaveGroupAsync()
    {
        HasLeftGroup = true;
        await PauseAsync();
    }

    /// <summary>Zet het geluid voor het vergrendelscherm weer aan, bijvoorbeeld na een telefoontje.</summary>
    public async Task ResumeTrackAsync()
    {
        await PlayTrackAsync();
        Changed?.Invoke();
    }

    /// <summary>Begint een nieuwe loop, of gaat verder met de loop die er al is. Dan telt <paramref name="run"/> niet.</summary>
    public async Task StartAsync(RunStart? run = null)
    {
        var isNew = Recorder is null;
        if (Recorder is null)
        {
            run ??= new RunStart();
            Recorder = new RunRecorder { AutoPause = run is { AutoPause: true, Plan: null } };
            Intervals = run.Plan is null ? null : new IntervalProgress(run.Plan);
            ScheduleOnly = run is { ScheduleOnly: true, Plan: not null };
            Route = ScheduleOnly ? null : run.Route;
            GoalMeters = ScheduleOnly || Route is not null ? null : run.GoalMeters;
            (_plannedRunId, _spokenKilometers) = (run.PlannedRunId, 0);
        }

        var now = time.GetUtcNow();
        if (Group is not null && Intervals is not null)
        {
            // De groep liep door; haak in waar die nu is.
            Intervals = IntervalProgress.At(Intervals.Plan, now - Group.StartedAt, ActiveTime, Recorder.DistanceMeters);
            if (IsDone)
            {
                await DeleteDraftAsync();
                Changed?.Invoke();
                return;
            }
        }

        Recorder.Start(now);
        Problem = null;
        ScheduleBlockEnd();
        if (ScreenOff)
        {
            await PlayTrackAsync();
        }
        else if (ScheduleOnly)
        {
            await device.KeepAwakeAsync(Self);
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
        MayScreenTurnOff = false;
        Changed?.Invoke();
    }

    /// <summary>Zet een eerder afgebroken opname klaar om verder te gaan of te bewaren.</summary>
    public async Task<bool> RestoreAsync()
    {
        if (IsActive || await data.GetDraftAsync() is not { } draft)
        {
            return false;
        }

        if (draft is { ScheduleOnly: true, Group: { } over } && over.IsOver(time.GetUtcNow()))
        {
            // De groep is klaar en er valt niets te bewaren.
            await DeleteDraftAsync();
            return false;
        }

        var autoPause = draft is { Intervals: null, Group: null } && !(await data.GetSettingsAsync()).KeepClockRunning;
        Recorder = RunRecorder.Restore(TrackCodec.Decode(draft.Track), draft.Active, autoPause);
        (Group, GoalMeters, _plannedRunId, _spokenKilometers) = (draft.Group, draft.GoalMeters, draft.PlannedRunId, Recorder.Kilometers.Count);
        if (draft.Intervals is { } intervals)
        {
            Intervals = new IntervalProgress(intervals);
            (ScheduleOnly, ScreenOff) = (draft.ScheduleOnly, draft.ScreenOff);
            if (ScreenOff)
            {
                await device.LoadTrackAsync(Self, Intervals.Plan.Name, WhistleTrack.For(Intervals.Plan), Intervals.Position(ActiveTime));
                await device.FollowGroupAsync(Group?.StartedAt);
            }
            else
            {
                await device.EnableSoundAsync();
            }
        }

        Route = (draft.RouteId is { } id ? await LoadRouteAsync(id) : null) ?? RouteOf(Group);
        Position = Recorder.PointCount > 0 ? Recorder.Points[^1] : null;
        if (Route is not null && !ScheduleOnly)
        {
            foreach (var point in Recorder.Points)
            {
                Route.Follower.Update(point);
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
    public async Task<Activity?> FinishAsync(string title, ActivityType type, Guid? shoeId)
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
            Duration = ActiveTime,
            Blocks = Intervals?.Results(ActiveTime, Recorder.DistanceMeters) is { Count: > 0 } blocks ? blocks : null,
            ShoeId = shoeId,
        };
        await data.SaveRecordingAsync(activity, track, _plannedRunId);
        await ResetAsync();
        return activity;
    }

    /// <summary>Gaat meteen door naar het volgende blok, bijvoorbeeld na 400 meter op de baan.</summary>
    public async Task SkipBlockAsync()
    {
        if (Group is null && Recorder is { State: RecorderState.Running } && Intervals is not null)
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
    public async Task OnPosition(double latitude, double longitude, double accuracy, double? altitude, double? speed, double timestamp)
    {
        Problem = null;
        Position = new TrackPoint(latitude, longitude);
        if (accuracy <= MaxFollowAccuracyMeters && IsRunning)
        {
            Route?.Follower.Update(Position.Value);
        }

        // Sommige telefoons geven -1 als ze de snelheid niet weten.
        var fix = new GpsFix(latitude, longitude, accuracy, altitude, speed is >= 0 ? speed : null, DateTimeOffset.FromUnixTimeMilliseconds((long)timestamp));
        var added = Recorder?.Add(fix, time.GetUtcNow()) ?? false;
        await AdvanceAsync();
        Changed?.Invoke();
        await SpeakKilometerAsync();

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

    /// <summary>Of het scherm aan blijft. Gaat het uit, dan stopt de GPS; dat wil de loper op tijd weten.</summary>
    [JSInvokable]
    public void OnScreenHeld(bool held)
    {
        MayScreenTurnOff = !held;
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
        else if (Group is not null)
        {
            // Pauzeren kan niet in een groep: alleen het geluid viel weg, het schema loopt door.
            IsMuted = !playing && Recorder is { State: RecorderState.Running };
            Changed?.Invoke();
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
        (Recorder, Intervals, Route, GoalMeters, Position, Group) = (null, null, null, null, null, null);
        (ScheduleOnly, ScreenOff, Problem, IsMuted, HasLeftGroup, MayScreenTurnOff) = (false, false, null, false, false, false);
        ScheduleBlockEnd();
        await device.DisableSoundAsync();
        await device.UnloadTrackAsync();
        Changed?.Invoke();
    }

    private async Task SetGroupAsync(GroupRun? group)
    {
        Group = group;
        if (ScreenOff)
        {
            await device.FollowGroupAsync(group?.StartedAt);
        }

        await SaveDraftAsync();
        Changed?.Invoke();
    }

    /// <summary>Zegt de afstand en het tempo als er een kilometer vol is.</summary>
    private async Task SpeakKilometerAsync()
    {
        if (Recorder is not { Kilometers: { } kilometers } || kilometers.Count <= _spokenKilometers)
        {
            return;
        }

        _spokenKilometers = kilometers.Count;
        try
        {
            if (!(await data.GetSettingsAsync()).MuteKilometers)
            {
                var last = kilometers.Count > 1 ? kilometers[^1] - kilometers[^2] : kilometers[^1];
                await device.SayAsync(Spoken.Kilometer(kilometers.Count, last, kilometers[^1]));
            }
        }
        catch (Exception e) when (e is StorageException or JSException)
        {
            // De stem is een extra; de opname gaat voor.
        }
    }

    /// <summary>De route uit een uitnodiging. Die staat niet tussen de bewaarde routes en heeft dus geen nummer.</summary>
    private static FollowedRoute? RouteOf(GroupRun? group) =>
        group?.Route is { } line ? new FollowedRoute(Guid.Empty, group.RouteName ?? "Route", new RouteFollower(TrackCodec.Decode(line))) : null;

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
            MayScreenTurnOff = false;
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
                TrackCodec.Encode(Recorder.ToTrack()), ActiveTime, time.GetLocalNow(), Intervals?.State, ScheduleOnly, ScreenOff, Route?.Id, Group, _plannedRunId, GoalMeters));
        }
        catch (StorageException e)
        {
            // De opname zelf loopt door in het geheugen; de loper moet wel weten dat er geen vangnet is.
            Problem = e.Message;
        }
    }
}
