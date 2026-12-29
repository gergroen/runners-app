using RunnersApp.Core.Activities;

namespace RunnersApp.Core.Tracks;

public enum RecorderState
{
    Idle,
    Running,
    Paused,
}

/// <summary>Wat er onderweg niet gemeten is, bijvoorbeeld omdat de telefoon op slot ging.</summary>
/// <param name="Time">Hoe lang de GPS in totaal zweeg.</param>
/// <param name="Meters">Hoeveel het spoor daar in een rechte lijn oversloeg.</param>
/// <param name="NoticedAt">Wanneer de GPS voor het laatst terugkwam.</param>
public sealed record MissedStretch(TimeSpan Time, double Meters, DateTimeOffset NoticedAt);

/// <summary>Zet ruwe GPS-metingen om in een spoor en filtert onbruikbare metingen eruit.</summary>
public sealed class RunRecorder
{
    private const double MaxAccuracyMeters = 30;
    private const double MaxSpeedMetersPerSecond = 10;

    // Ruis telt bij elke stap opnieuw mee, dus kleine stapjes maken een loop te lang. Hoe slechter het signaal, hoe groter de stap.
    private const double MinStepMeters = 5;
    private const double MaxStepMeters = 15;

    /// <summary>Het laatste stukje voor een pauze telt al mee vanaf deze afstand.</summary>
    private const double MinLastStepMeters = 3;

    // Twee punten liggen gewoon hooguit een paar stappen uit elkaar, ook na een stoplicht. Dit is dus een gat.
    private static readonly TimeSpan MinGap = TimeSpan.FromSeconds(30);
    private const double MinGapMeters = 100;

    private static readonly TimeSpan PaceWindow = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan MinPaceWindow = TimeSpan.FromSeconds(10);

    /// <summary>Zo lang zonder nieuw punt zegt het tempo niets meer.</summary>
    private static readonly TimeSpan PaceExpires = TimeSpan.FromSeconds(15);

    private readonly List<TrackPoint> _points = [];
    private readonly List<TimeSpan> _kilometers = [];
    private readonly StillDetector _still = new();
    private bool _startSegment;
    private double _distance;
    private TimeSpan _active;
    private DateTimeOffset? _activeSince;

    /// <summary>De laatste bruikbare meting die nog geen hele stap verder was.</summary>
    private TrackPoint? _pending;

    /// <summary>Vanaf dit punt telt het tempo van nu: daarvoor stond de loper stil.</summary>
    private int _paceFrom;
    private DateTimeOffset _lastPointAt;

    public RecorderState State { get; private set; }

    /// <summary>Zet de klok stil zolang de loper stilstaat.</summary>
    public bool AutoPause { get; init; }

    /// <summary>De klok staat vanzelf stil, en gaat vanzelf weer lopen.</summary>
    public bool IsAutoPaused => State == RecorderState.Running && _activeSince is null;

    public double DistanceMeters => _distance;

    public int PointCount => _points.Count;

    /// <summary>De punten tot nu toe; groeit mee met de opname.</summary>
    public IReadOnlyList<TrackPoint> Points => _points;

    /// <summary>De looptijd bij elke hele kilometer.</summary>
    public IReadOnlyList<TimeSpan> Kilometers => _kilometers;

    /// <summary>Nauwkeurigheid van de laatste meting in meters, ook als die is afgekeurd.</summary>
    public double? LastAccuracyMeters { get; private set; }

    /// <summary>De stukken waarin de GPS zweeg, of <c>null</c> als die er niet waren.</summary>
    public MissedStretch? Missed { get; private set; }

    public void Start(DateTimeOffset now)
    {
        if (State == RecorderState.Running)
        {
            return;
        }

        _startSegment = _points.Count > 0;
        _activeSince = now;
        State = RecorderState.Running;
        Forget();
    }

    public void Pause(DateTimeOffset now)
    {
        if (State != RecorderState.Running)
        {
            return;
        }

        if (_pending is { } last && !_still.IsStill && _points.Count > 0 && Geo.Distance(_points[^1], last) >= MinLastStepMeters)
        {
            Append(last, now);
        }

        _active = ActiveTime(now);
        _activeSince = null;
        State = RecorderState.Paused;
        Forget();
    }

    public TimeSpan ActiveTime(DateTimeOffset now) =>
        _activeSince is { } since && now > since ? _active + (now - since) : _active;

    /// <summary>Het tempo van de laatste halve minuut, of <c>null</c> als de loper stilstaat of de GPS zwijgt.</summary>
    public TimeSpan? CurrentPace(DateTimeOffset now)
    {
        if (State != RecorderState.Running || _still.IsStill || _points.Count - _paceFrom < 2 || now - _lastPointAt > PaceExpires)
        {
            return null;
        }

        var last = _points[^1].Time!.Value;
        var meters = 0d;
        var from = last;
        for (var i = _points.Count - 1; i > _paceFrom && last - _points[i - 1].Time!.Value <= PaceWindow; i--)
        {
            meters += Geo.Distance(_points[i - 1], _points[i]);
            from = _points[i - 1].Time!.Value;
        }

        return last - from < MinPaceWindow ? null : Paces.PerKilometer(meters, last - from);
    }

    /// <param name="fix">De meting.</param>
    /// <param name="now">Het moment waarop hij binnenkwam. De klok van de GPS kan een andere tijd aanwijzen.</param>
    /// <returns><c>true</c> als de meting aan het spoor is toegevoegd.</returns>
    public bool Add(GpsFix fix, DateTimeOffset now)
    {
        LastAccuracyMeters = fix.AccuracyMeters;
        if (State != RecorderState.Running || fix.AccuracyMeters > MaxAccuracyMeters || !Geo.IsValid(fix.Latitude, fix.Longitude))
        {
            return false;
        }

        if (_still.Update(fix))
        {
            SwitchClock(now);
        }

        // De hoogte ontbreekt soms bij losse metingen; een gat zou de hele hoogtelijn onbruikbaar maken.
        var known = fix.Elevation ?? (_points.Count > 0 ? _points[^1].Elevation : null);
        var point = new TrackPoint(fix.Latitude, fix.Longitude, known, fix.Time, _startSegment);
        if (_points.Count > 0 && !_startSegment)
        {
            var previous = _points[^1];
            var meters = Geo.Distance(previous, point);
            var seconds = (fix.Time - previous.Time!.Value).TotalSeconds;
            if (_still.IsStill || seconds <= 0 || meters / seconds > MaxSpeedMetersPerSecond)
            {
                return false;
            }

            if (meters < Math.Clamp(fix.AccuracyMeters, MinStepMeters, MaxStepMeters))
            {
                _pending = point;
                return false;
            }
        }

        Append(point, now);
        return true;
    }

    public Track ToTrack()
    {
        // Metingen van voor de eerste bekende hoogte krijgen die eerste hoogte.
        var first = _points.Find(p => p.Elevation is not null).Elevation;
        return new Track(_points.Select(p => p with { Elevation = p.Elevation ?? first }));
    }

    /// <summary>Gaat gepauzeerd verder met een eerder bewaard spoor, bijvoorbeeld na een herstart.</summary>
    public static RunRecorder Restore(Track track, TimeSpan active, bool autoPause = false)
    {
        var recorder = new RunRecorder { _distance = track.DistanceMeters, _active = active, State = RecorderState.Paused, AutoPause = autoPause };
        foreach (var point in track.Points)
        {
            recorder.NoteGap(point, DateTimeOffset.MinValue);
            recorder._points.Add(point);
        }

        var total = TimeSpan.Zero;
        foreach (var split in track.Splits().Where(s => s.Number * 1000 <= track.DistanceMeters))
        {
            total += split.Duration;
            recorder._kilometers.Add(total);
        }

        return recorder;
    }

    private void Append(TrackPoint point, DateTimeOffset now)
    {
        NoteGap(point, now);
        if (_points.Count > 0 && !point.StartsSegment)
        {
            var meters = Geo.Distance(_points[^1], point);
            var step = point.Time!.Value - _points[^1].Time!.Value;
            _distance += meters;
            while (_distance >= (_kilometers.Count + 1) * 1000)
            {
                // De kilometer was al iets eerder vol dan dit punt.
                var over = (_distance - ((_kilometers.Count + 1) * 1000)) / meters;
                var at = ActiveTime(now) - (step * over);
                _kilometers.Add(_kilometers.Count > 0 && at < _kilometers[^1] ? _kilometers[^1] : at);
            }
        }

        _points.Add(point);
        (_startSegment, _pending, _lastPointAt) = (false, null, now);
    }

    private void NoteGap(TrackPoint next, DateTimeOffset now)
    {
        if (_points.Count == 0 || next.StartsSegment || next.Time - _points[^1].Time is not { } time || time < MinGap)
        {
            return;
        }

        var meters = Geo.Distance(_points[^1], next);
        if (meters >= MinGapMeters)
        {
            Missed = new MissedStretch((Missed?.Time ?? TimeSpan.Zero) + time, (Missed?.Meters ?? 0) + meters, now);
        }
    }

    /// <summary>De loper is gestopt of vertrokken; dat blijkt altijd pas een paar tellen later.</summary>
    private void SwitchClock(DateTimeOffset now)
    {
        _pending = null;
        if (!_still.IsStill)
        {
            _paceFrom = _points.Count;
            if (_activeSince is null)
            {
                _activeSince = now - _still.Delay;
            }
        }
        else if (AutoPause && _activeSince is { } since)
        {
            var stopped = now - _still.Delay;
            _active += stopped > since ? stopped - since : TimeSpan.Zero;
            _activeSince = null;
        }
    }

    /// <summary>Wat er voor een pauze gemeten is, zegt niets over erna.</summary>
    private void Forget()
    {
        _still.Clear();
        (_pending, _paceFrom) = (null, _points.Count);
    }
}
