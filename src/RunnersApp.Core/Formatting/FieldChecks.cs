using System.Globalization;
using RunnersApp.Core.Activities;
using RunnersApp.Core.Intervals;

namespace RunnersApp.Core.Formatting;

/// <summary>Zegt van een ingevuld veld wat eraan schort, of <c>null</c> als het klopt. De tekst is voor de loper.</summary>
public static class FieldChecks
{
    public const double MinKilometers = 0.01;
    public const double MaxKilometers = 1_000;

    /// <summary>Sneller loopt niemand, ook geen 100 meter: dan is de tijd of de afstand een tikfout.</summary>
    public static readonly TimeSpan FastestPace = TimeSpan.FromSeconds(90);

    public static readonly TimeSpan SlowestPace = TimeSpan.FromHours(1);

    private static readonly DateTime Earliest = new(1950, 1, 1, 0, 0, 0, DateTimeKind.Unspecified);

    /// <summary>Leest wat een invoerveld voor datum en tijd teruggeeft.</summary>
    public static bool TryParseStart(string? text, out DateTime start) =>
        DateTime.TryParseExact(text, ["yyyy-MM-dd'T'HH:mm", "yyyy-MM-dd'T'HH:mm:ss"], CultureInfo.InvariantCulture, DateTimeStyles.None, out start);

    /// <summary>Zoals een invoerveld voor datum en tijd het wil.</summary>
    public static string StartText(DateTime start) => start.ToString("yyyy-MM-dd'T'HH:mm", CultureInfo.InvariantCulture);

    public static string? Start(string? text, DateTime now) =>
        !TryParseStart(text, out var start) ? "Vul een datum en een tijd in."
        : start > now ? "Dit moment moet nog komen. Kijk de datum en de tijd na."
        : start < Earliest ? "Kijk het jaar na."
        : null;

    /// <summary>Wanneer een loop begon. Met de tijd erbij moet hij ook al klaar zijn.</summary>
    public static string? Start(string? text, string? duration, DateTime now) =>
        Start(text, now) is { } problem ? problem
        : TryParseStart(text, out var start) && Dutch.TryParseDuration(duration, out var time) && start + time > now
            ? $"Een loop van {Dutch.Duration(time)} die toen begon, is nog niet klaar. Kijk de datum en de tijd na."
            : null;

    /// <summary>Een naam die nog vrij is: in een keuzelijst zie je alleen de naam.</summary>
    public static string? Name(string? text, IReadOnlySet<string> others, string problem) =>
        text?.Trim() is { Length: > 0 } name && others.Contains(name) ? problem : null;

    /// <summary>Wanneer een geplande loop begint.</summary>
    public static string? PlannedStart(string? text, DateTime now) =>
        !TryParseStart(text, out var start) ? "Vul een datum en een tijd in."
        : start <= now ? "Dit moment is al geweest. Kies een moment dat nog komt."
        : start > now.AddYears(2) ? "Kijk het jaar na."
        : null;

    public static string? Distance(string? kilometers) =>
        !Dutch.TryParseNumber(kilometers, out var value) || value < MinKilometers ? "Vul de afstand in kilometers in, bijvoorbeeld 10,5."
        : value > MaxKilometers ? $"Vul hoogstens {Dutch.Number(MaxKilometers)} km in. De afstand is in kilometers, niet in meters."
        : null;

    /// <summary>Kilometers tussen twee grenzen, zoals een weekdoel of de lengte van een rondje.</summary>
    /// <param name="text">Wat de loper invult.</param>
    /// <param name="minMeters">De kleinste waarde die mag.</param>
    /// <param name="maxMeters">De grootste.</param>
    /// <param name="mayBeEmpty">Of het veld leeg mag blijven.</param>
    public static string? Kilometers(string? text, double minMeters, double maxMeters, bool mayBeEmpty = false) =>
        mayBeEmpty && string.IsNullOrWhiteSpace(text) ? null
        : Dutch.TryParseNumber(text, out var value) && value * 1000 >= minMeters && value * 1000 <= maxMeters ? null
        : $"Vul kilometers in, van {Dutch.Number(minMeters / 1000)} tot {Dutch.Number(maxMeters / 1000)}.";

    /// <summary>Leest wat een invoerveld voor een tijdstip teruggeeft.</summary>
    public static bool TryParseTime(string? text, out TimeOnly time) =>
        TimeOnly.TryParseExact(text, ["HH:mm", "HH:mm:ss"], CultureInfo.InvariantCulture, DateTimeStyles.None, out time);

    /// <summary>De tijd van een loop. Past hij niet bij de afstand, dan staat er een te mooi record in de statistieken.</summary>
    public static string? RunTime(string? text, string? kilometers)
    {
        if (!Dutch.TryParseDuration(text, out var time))
        {
            return "Vul de tijd in als u:mm:ss of mm:ss, bijvoorbeeld 52:30.";
        }

        if (Distance(kilometers) is not null || !Dutch.TryParseNumber(kilometers, out var value))
        {
            return null;
        }

        var pace = Paces.PerKilometer(value * 1000, time)!.Value;
        if (pace < FastestPace)
        {
            // 1:30 is anderhalve minuut, maar wie 15 km invult, bedoelt anderhalf uur.
            var hours = $"{text!.Trim()}:00";
            var isMeant = Dutch.TryParseDuration(hours, out var longer)
                && Paces.PerKilometer(value * 1000, longer) is { } longerPace && longerPace >= FastestPace && longerPace < SlowestPace;
            return $"Dat is {Dutch.Pace(pace)}, en zo snel loopt niemand. {(isMeant ? $"Bedoel je {hours}?" : "Kijk de tijd en de afstand na.")}";
        }

        return pace >= SlowestPace ? "Dat is meer dan een uur per kilometer. Kijk de tijd en de afstand na." : null;
    }

    /// <summary>Een doeltempo of geschat tempo; leeg mag.</summary>
    public static string? Pace(string? text) =>
        string.IsNullOrWhiteSpace(text) || Dutch.TryParsePace(text, out _) ? null : "Vul minuten per kilometer in, van 2:00 tot 20:00. Bijvoorbeeld 5:30.";

    public static string? Repeats(string? text) =>
        TryParseRepeats(text, out _) ? null : $"Vul een getal in van 1 tot en met {IntervalPlan.MaxRepeats}.";

    public static bool TryParseRepeats(string? text, out int repeats) =>
        int.TryParse(text?.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out repeats) && repeats is >= 1 and <= IntervalPlan.MaxRepeats;

    /// <summary>Het aantal series van een schema met blokgroepen.</summary>
    /// <param name="text">Wat de loper invult.</param>
    /// <param name="steps">Hoeveel blokken er in een serie zitten, met alle herhalingen van de groepen.</param>
    public static string? Series(string? text, int steps) =>
        !TryParseRepeats(text, out var series) ? Repeats(text)
        : series * steps > IntervalPlan.MaxSteps ? $"Samen zijn dit {Dutch.Number(series * steps)} blokken, en meer dan {Dutch.Number(IntervalPlan.MaxSteps)} kan niet. Herhaal minder vaak."
        : null;

    /// <summary>De warming-up of cooling-down; leeg mag.</summary>
    public static string? OptionalBlockTime(string? text) => string.IsNullOrWhiteSpace(text) ? null : BlockTime(text);

    public static string? BlockTime(string? text) =>
        !Dutch.TryParseDuration(text, out var time) ? "Vul een tijd in, bijvoorbeeld 1:30."
        : time < IntervalBlock.MinDuration ? $"Een blok duurt minstens {Dutch.Number(IntervalBlock.MinDuration.TotalSeconds)} seconden."
        : time > IntervalBlock.MaxDuration ? $"Een blok duurt hoogstens {Dutch.Number(IntervalBlock.MaxDuration.TotalHours)} uur."
        : null;

    public static string? BlockMeters(string? text) =>
        Dutch.TryParseNumber(text, out var meters) && meters is >= IntervalBlock.MinMeters and <= IntervalBlock.MaxMeters
            ? null
            : $"Vul meters in, van {Dutch.Number(IntervalBlock.MinMeters)} tot {Dutch.Number(IntervalBlock.MaxMeters)}. Bijvoorbeeld 400.";
}
