using RunnersApp.Core.Activities;

namespace RunnersApp.Core.Tracks;

/// <summary>Een kilometer (of het laatste stukje) van een loop.</summary>
public sealed record Split(int Number, double DistanceMeters, TimeSpan Duration, double? ElevationChange)
{
    public TimeSpan? Pace => Paces.PerKilometer(DistanceMeters, Duration);
}

/// <summary>Een GPS-spoor met de berekeningen die erop rusten.</summary>
public sealed class Track
{
    /// <summary>Langzamer dan dit (1,8 km/u) geldt als stilstaan.</summary>
    private const double MovingSpeed = 0.5;

    /// <summary>Hoogteverschillen kleiner dan dit zijn GPS-ruis.</summary>
    private const double ElevationNoiseMeters = 3;

    /// <summary>Een sprong van meer dan dit, sneller dan een mens kan lopen, is een GPS-fout.</summary>
    private const double JumpMeters = 30;
    private const double MaxSpeed = 10;

    /// <summary>Sneller dan het wereldrecord op de kilometer (2:11): dan klopt de meting niet.</summary>
    private const double FastestSecondsPerKilometer = 130;

    private readonly double[] _distance;
    private readonly double[] _elapsed;
    private readonly double[] _moving;

    /// <summary>Aantal onbetrouwbare stukken tot en met elk punt.</summary>
    private readonly int[] _faults;

    public Track(IEnumerable<TrackPoint> points)
    {
        TrackPoint[] all = [.. points];
        Points = all;
        HasTime = all.Length > 1 && all.All(p => p.Time is not null);
        HasElevation = all.Length > 1 && all.All(p => p.Elevation is not null);
        HasHeartRate = all.Any(p => p.HeartRate is not null);

        _distance = new double[all.Length];
        _elapsed = new double[all.Length];
        _moving = new double[all.Length];
        _faults = new int[all.Length];
        for (var i = 1; i < all.Length; i++)
        {
            var meters = all[i].StartsSegment ? 0 : Geo.Distance(all[i - 1], all[i]);
            _distance[i] = _distance[i - 1] + meters;

            // Een klok die terugspringt mag de tijd niet laten teruglopen.
            var measured = HasTime ? (all[i].Time!.Value - all[i - 1].Time!.Value).TotalSeconds : 0;
            var seconds = Math.Max(0, measured);
            _elapsed[i] = _elapsed[i - 1] + seconds;

            var isFault = measured < 0 || (meters > JumpMeters && meters > MaxSpeed * seconds);
            _faults[i] = _faults[i - 1] + (isFault ? 1 : 0);

            var isMoving = !all[i].StartsSegment && seconds > 0 && meters / seconds >= MovingSpeed;
            _moving[i] = _moving[i - 1] + (isMoving ? seconds : 0);
        }

        ElevationGainMeters = HasElevation ? CalculateElevationGain(all) : 0;
    }

    public IReadOnlyList<TrackPoint> Points { get; }

    public bool HasTime { get; }

    public bool HasElevation { get; }

    /// <summary>Er zijn metingen van een horloge bij. Er kunnen er ook ontbreken.</summary>
    public bool HasHeartRate { get; }

    public double DistanceMeters => _distance.Length == 0 ? 0 : _distance[^1];

    public DateTimeOffset? StartedAt => HasTime ? Points[0].Time : null;

    public TimeSpan Elapsed => TimeSpan.FromSeconds(_elapsed.Length == 0 ? 0 : _elapsed[^1]);

    public TimeSpan MovingTime => TimeSpan.FromSeconds(_moving.Length == 0 ? 0 : _moving[^1]);

    public double ElevationGainMeters { get; }

    /// <summary>De plek op een afstand langs het spoor; voorbij het eind is dat het laatste punt.</summary>
    public TrackPoint PointAt(double meters)
    {
        var index = FirstIndexAtOrAfter(meters);
        if (index == 0 || Points[index].StartsSegment)
        {
            return Points[index];
        }

        var (from, to) = (Points[index - 1], Points[index]);
        var length = _distance[index] - _distance[index - 1];
        var part = length <= 0 ? 1 : Math.Clamp((meters - _distance[index - 1]) / length, 0, 1);
        return new TrackPoint(
            double.Lerp(from.Latitude, to.Latitude, part),
            double.Lerp(from.Longitude, to.Longitude, part),
            from.Elevation is { } low && to.Elevation is { } high ? double.Lerp(low, high, part) : null);
    }

    /// <summary>Het stuk tussen twee afstanden langs het spoor.</summary>
    public IReadOnlyList<TrackPoint> Between(double from, double to) =>
        [PointAt(from), .. Points.Where((_, i) => _distance[i] > from && _distance[i] < to), PointAt(to)];

    /// <summary>De loop in even lange stukjes, voor een grafiek met tempo, hoogte en hartslag.</summary>
    /// <param name="count">Zoveel stukjes.</param>
    public IReadOnlyList<RunSample> Profile(int count)
    {
        // Over een korter stuk zegt het verschil tussen twee GPS-punten meer over de ruis dan over de loper.
        const double minWindow = 100;
        if (DistanceMeters < minWindow)
        {
            return [];
        }

        var length = DistanceMeters / count;
        var half = Math.Max(length, minWindow) / 2;
        return [.. Enumerable.Range(0, count).Select(i => Sample(i * length, (i + 1) * length))];

        RunSample Sample(double from, double to)
        {
            var middle = (from + to) / 2;
            var (start, end) = (Math.Max(0, middle - half), Math.Min(DistanceMeters, middle + half));
            var moving = TimeSpan.FromSeconds(HasTime ? ValueAt(_moving, end) - ValueAt(_moving, start) : 0);
            var beats = HasHeartRate
                ? Points.Skip(FirstIndexAtOrAfter(start)).Take(FirstIndexAtOrAfter(end) - FirstIndexAtOrAfter(start) + 1).Select(p => (double?)p.HeartRate).Average()
                : null;
            return new RunSample(from, to, Paces.PerKilometer(end - start, moving), PointAt(middle).Elevation, beats is { } beat ? (int)Math.Round(beat) : null);
        }
    }

    /// <summary>Kilometertijden in beweegtijd. Een laatste stukje korter dan 50 meter vervalt.</summary>
    public IReadOnlyList<Split> Splits(double every = 1000)
    {
        if (!HasTime || DistanceMeters < 50)
        {
            return [];
        }

        var elevations = HasElevation ? Points.Select(p => p.Elevation!.Value).ToArray() : null;
        var splits = new List<Split>();
        for (var start = 0d; DistanceMeters - start >= 50; start += every)
        {
            var end = Math.Min(start + every, DistanceMeters);
            splits.Add(new Split(
                splits.Count + 1,
                end - start,
                TimeSpan.FromSeconds(ValueAt(_moving, end) - ValueAt(_moving, start)),
                elevations is null ? null : ValueAt(elevations, end) - ValueAt(elevations, start)));
        }

        return splits;
    }

    /// <summary>De snelste aaneengesloten tijd per recordafstand, in verstreken tijd (pauzes tellen mee).</summary>
    public IReadOnlyList<BestEffort> BestEfforts() =>
        !HasTime
            ? []
            : [.. RaceDistance.All
                .Select(d => (d.Key, Seconds: FastestSeconds(d.Meters)))
                .Where(x => x.Seconds is not null)
                .Select(x => new BestEffort(x.Key, TimeSpan.FromSeconds(Math.Round(x.Seconds!.Value, 1))))];

    // Tijd is stuksgewijs lineair in afstand, dus het snelste venster begint of eindigt altijd op een punt.
    // Een venster met een meetfout erin telt niet: een GPS-sprong mag geen record opleveren.
    private double? FastestSeconds(double meters)
    {
        var fastestPossible = FastestSecondsPerKilometer * meters / 1000;
        double? best = null;
        for (var i = 0; i < _distance.Length; i++)
        {
            if (_distance[i] >= meters)
            {
                var start = Math.Max(1, FirstIndexAtOrAfter(_distance[i] - meters));
                Consider(_elapsed[i] - ValueAt(_elapsed, _distance[i] - meters), _faults[i] - _faults[start - 1]);
            }

            if (_distance[i] + meters <= DistanceMeters)
            {
                var end = FirstIndexAtOrAfter(_distance[i] + meters);
                Consider(ValueAt(_elapsed, _distance[i] + meters) - _elapsed[i], _faults[end] - _faults[i]);
            }
        }

        return best;

        void Consider(double seconds, int faults)
        {
            if (faults == 0 && seconds >= fastestPossible && !(seconds >= best))
            {
                best = seconds;
            }
        }
    }

    /// <summary>Interpoleert een waarde per punt naar een afstand langs het spoor.</summary>
    private double ValueAt(double[] values, double meters)
    {
        var index = FirstIndexAtOrAfter(meters);
        if (index == 0)
        {
            return values[0];
        }

        var length = _distance[index] - _distance[index - 1];
        return length <= 0
            ? values[index]
            : double.Lerp(values[index - 1], values[index], (meters - _distance[index - 1]) / length);
    }

    private int FirstIndexAtOrAfter(double meters)
    {
        var low = 0;
        var high = _distance.Length - 1;
        while (low < high)
        {
            var middle = (low + high) / 2;
            if (_distance[middle] < meters)
            {
                low = middle + 1;
            }
            else
            {
                high = middle;
            }
        }

        return low;
    }

    private static double CalculateElevationGain(TrackPoint[] points)
    {
        var gain = 0d;
        var reference = points[0].Elevation!.Value;
        foreach (var point in points)
        {
            var difference = point.Elevation!.Value - reference;
            if (Math.Abs(difference) >= ElevationNoiseMeters)
            {
                gain += Math.Max(0, difference);
                reference = point.Elevation.Value;
            }
        }

        return gain;
    }
}
