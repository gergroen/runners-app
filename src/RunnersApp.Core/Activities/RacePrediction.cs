namespace RunnersApp.Core.Activities;

/// <summary>Wat iemand op een afstand waarschijnlijk loopt, gerekend vanaf een tijd op een andere afstand.</summary>
/// <param name="Distance">De afstand waar het om gaat.</param>
/// <param name="Time">De verwachte tijd.</param>
/// <param name="From">De afstand waar de tijd vandaan komt.</param>
/// <param name="Activity">De loop met die tijd.</param>
public sealed record RacePrediction(RaceDistance Distance, TimeSpan Time, RaceDistance From, Activity Activity)
{
    /// <summary>Oudere tijden zeggen weinig over wat iemand nu kan.</summary>
    public const int Months = 6;

    /// <summary>De formule van Pete Riegel: wie twee keer zo ver loopt, doet er 2 tot de macht 1,06 keer zo lang over.</summary>
    private const double Fatigue = 1.06;

    /// <summary>Verder vooruit rekenen wordt gokken: een snelle kilometer zegt niets over een marathon.</summary>
    private const double MaxStretch = 4.3;

    private static readonly string[] Targets = ["5k", "10k", "hm", "m"];

    /// <summary>De snelste schatting per afstand, uit de tijden van het laatste halfjaar.</summary>
    public static IReadOnlyList<RacePrediction> For(IEnumerable<Activity> activities, DateOnly today)
    {
        var records = Statistics.Records(activities.Where(a => a.Date > today.AddMonths(-Months)));
        return
        [
            .. Targets.Select(key => RaceDistance.Find(key)!).SelectMany(target => records
                .Where(r => target.Meters / r.Distance.Meters <= MaxStretch)
                .Select(r => new RacePrediction(target, r.Duration * Math.Pow(target.Meters / r.Distance.Meters, Fatigue), r.Distance, r.Activity))
                .OrderBy(p => p.Time)
                .Take(1)),
        ];
    }
}
