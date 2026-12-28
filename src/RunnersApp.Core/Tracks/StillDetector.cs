namespace RunnersApp.Core.Tracks;

/// <summary>
/// Kijkt of de loper stilstaat. Een GPS zwerft dan gewoon door: zonder deze controle komen er voor een stoplicht
/// tientallen meters per minuut bij.
/// </summary>
internal sealed class StillDetector
{
    /// <summary>Zo ver terug kijken: langer is zekerder, maar dan duurt het ook langer voor het opvalt.</summary>
    private const double WindowSeconds = 10;

    /// <summary>De GPS-snelheid zegt het al na een paar tellen.</summary>
    private const double SpeedWindowSeconds = 4;

    // Langzaam wandelen is ongeveer 1 meter per seconde. Weer vertrekken vraagt iets meer, anders gaat het heen en weer.
    private const double StopSpeed = 0.6;
    private const double StopDrift = 0.7;
    private const double GoSpeed = 1;
    private const double GoDrift = 1.1;

    private readonly List<GpsFix> _fixes = [];

    /// <summary>Sommige telefoons geven als snelheid altijd 0 door. Hij telt pas als hij een keer iets zei.</summary>
    private bool _knowsSpeed;

    public bool IsStill { get; private set; }

    /// <summary>Zoveel eerder dan de laatste meting begon het stilstaan of het lopen waarschijnlijk.</summary>
    public TimeSpan Delay { get; private set; }

    public void Clear()
    {
        _fixes.Clear();
        IsStill = false;
    }

    /// <returns><c>true</c> als de loper net is gestopt of vertrokken.</returns>
    public bool Update(GpsFix fix)
    {
        if (_fixes.Count > 0 && fix.Time <= _fixes[^1].Time)
        {
            return false;
        }

        _knowsSpeed |= fix.Speed >= GoSpeed;
        _fixes.Add(fix);
        _fixes.RemoveAll(f => Age(f) > WindowSeconds);
        var (isStill, delay) = Judge(fix);
        if (isStill == IsStill)
        {
            return false;
        }

        (IsStill, Delay) = (isStill, TimeSpan.FromSeconds(delay));
        return true;
    }

    private double Age(GpsFix fix) => (_fixes[^1].Time - fix.Time).TotalSeconds;

    private (bool IsStill, double Delay) Judge(GpsFix fix)
    {
        if (fix.Speed is null || !_knowsSpeed)
        {
            // Zonder metingen van een poosje terug valt er niets te vergelijken.
            return Drift() is not { } net ? (IsStill, 0) : IsStill ? (net < GoDrift, 4) : (net < StopDrift, 6);
        }

        var speeds = _fixes.Where(f => f.Speed is not null && Age(f) < SpeedWindowSeconds).Select(f => f.Speed!.Value).Order().ToList();
        var speed = speeds[speeds.Count / 2];
        return IsStill ? (speed < GoSpeed, 2) : (speed < StopSpeed && Age(_fixes[0]) >= SpeedWindowSeconds - 1, 2);
    }

    /// <summary>Hoe hard de loper echt vooruitkomt: van het gemiddelde van de oudste metingen naar dat van de nieuwste.</summary>
    private double? Drift()
    {
        var old = Average(f => Age(f) > WindowSeconds - 3);
        var recent = Average(f => Age(f) < 3);
        return old is { } from && recent is { } to
            ? Geo.Distance(from.Place, to.Place) / (from.Age - to.Age)
            : null;
    }

    private (TrackPoint Place, double Age)? Average(Func<GpsFix, bool> filter)
    {
        var fixes = _fixes.Where(filter).ToList();
        return fixes.Count == 0
            ? null
            : (new TrackPoint(fixes.Average(f => f.Latitude), fixes.Average(f => f.Longitude)), fixes.Average(Age));
    }
}
