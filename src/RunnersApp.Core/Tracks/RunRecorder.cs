namespace RunnersApp.Core.Tracks;

public enum RecorderState
{
    Idle,
    Running,
    Paused,
}

/// <summary>Zet ruwe GPS-metingen om in een spoor en filtert onbruikbare metingen eruit.</summary>
public sealed class RunRecorder
{
    private const double MaxAccuracyMeters = 30;
    private const double MinStepMeters = 3;
    private const double MaxSpeedMetersPerSecond = 10;

    private readonly List<TrackPoint> _points = [];
    private bool _startSegment;
    private double _distance;
    private TimeSpan _active;
    private DateTimeOffset? _activeSince;

    public RecorderState State { get; private set; }

    public double DistanceMeters => _distance;

    public int PointCount => _points.Count;

    /// <summary>De punten tot nu toe; groeit mee met de opname.</summary>
    public IReadOnlyList<TrackPoint> Points => _points;

    /// <summary>Nauwkeurigheid van de laatste meting in meters, ook als die is afgekeurd.</summary>
    public double? LastAccuracyMeters { get; private set; }

    public void Start(DateTimeOffset now)
    {
        if (State == RecorderState.Running)
        {
            return;
        }

        _startSegment = _points.Count > 0;
        _activeSince = now;
        State = RecorderState.Running;
    }

    public void Pause(DateTimeOffset now)
    {
        if (State != RecorderState.Running)
        {
            return;
        }

        _active = ActiveTime(now);
        _activeSince = null;
        State = RecorderState.Paused;
    }

    public TimeSpan ActiveTime(DateTimeOffset now) =>
        _activeSince is { } since && now > since ? _active + (now - since) : _active;

    /// <returns><c>true</c> als de meting aan het spoor is toegevoegd.</returns>
    public bool Add(double latitude, double longitude, double accuracyMeters, double? elevation, DateTimeOffset time)
    {
        LastAccuracyMeters = accuracyMeters;
        if (State != RecorderState.Running || accuracyMeters > MaxAccuracyMeters || !Geo.IsValid(latitude, longitude))
        {
            return false;
        }

        // De hoogte ontbreekt soms bij losse metingen; een gat zou de hele hoogtelijn onbruikbaar maken.
        var known = elevation ?? (_points.Count > 0 ? _points[^1].Elevation : null);
        var point = new TrackPoint(latitude, longitude, known, time, _startSegment);
        if (_points.Count > 0 && !_startSegment)
        {
            var previous = _points[^1];
            var meters = Geo.Distance(previous, point);
            var seconds = (time - previous.Time!.Value).TotalSeconds;
            if (seconds <= 0 || meters < MinStepMeters || meters / seconds > MaxSpeedMetersPerSecond)
            {
                return false;
            }

            _distance += meters;
        }

        _points.Add(point);
        _startSegment = false;
        return true;
    }

    public Track ToTrack()
    {
        // Metingen van voor de eerste bekende hoogte krijgen die eerste hoogte.
        var first = _points.Find(p => p.Elevation is not null).Elevation;
        return new Track(_points.Select(p => p with { Elevation = p.Elevation ?? first }));
    }

    /// <summary>Gaat gepauzeerd verder met een eerder bewaard spoor, bijvoorbeeld na een herstart.</summary>
    public static RunRecorder Restore(Track track, TimeSpan active)
    {
        var recorder = new RunRecorder { _distance = track.DistanceMeters, _active = active, State = RecorderState.Paused };
        recorder._points.AddRange(track.Points);
        return recorder;
    }
}
