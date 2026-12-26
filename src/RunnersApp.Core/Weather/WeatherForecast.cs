namespace RunnersApp.Core.Weather;

/// <param name="Time">Het tijdstip van temperatuur en wind, en het eind van het kwartier waarin de neerslag valt.</param>
public readonly record struct WeatherStep(DateTimeOffset Time, double Temperature, Wind Wind, Precipitation Precipitation);

public readonly record struct WeatherHour(DateTimeOffset From, DateTimeOffset To, Precipitation Precipitation);

/// <summary>De verwachting voor een plek, per kwartier.</summary>
public sealed class WeatherForecast(IReadOnlyList<WeatherStep> steps)
{
    public static readonly TimeSpan StepLength = TimeSpan.FromMinutes(15);

    public IReadOnlyList<WeatherStep> Steps { get; } = steps;

    /// <summary>Of er voor de hele periode cijfers zijn.</summary>
    public bool Covers(DateTimeOffset from, DateTimeOffset to) =>
        Steps.Count > 0 && Steps[0].Time - StepLength <= from && Steps[^1].Time >= to;

    /// <summary>De cijfers die het dichtst bij dit tijdstip liggen.</summary>
    public WeatherStep At(DateTimeOffset time) => Steps.MinBy(s => (s.Time - time).Duration());

    /// <summary>Wat er in een periode valt. Een kwartier dat er half in valt, telt voor de helft.</summary>
    public Precipitation Between(DateTimeOffset from, DateTimeOffset to)
    {
        var (water, snow) = (0d, 0d);
        foreach (var step in Steps)
        {
            var start = step.Time - StepLength;
            var overlap = (step.Time < to ? step.Time : to) - (start > from ? start : from);
            if (overlap > TimeSpan.Zero)
            {
                var part = overlap / StepLength;
                water += step.Precipitation.WaterMillimeters * part;
                snow += step.Precipitation.SnowCentimeters * part;
            }
        }

        return new Precipitation(water, snow);
    }

    /// <summary>De neerslag per uur, geteld vanaf een tijdstip en dus niet per heel uur.</summary>
    public IReadOnlyList<WeatherHour> Hours(DateTimeOffset from, int count) =>
        [.. Enumerable.Range(0, count).Select(i => (From: from.AddHours(i), To: from.AddHours(i + 1))).Select(h => new WeatherHour(h.From, h.To, Between(h.From, h.To)))];
}
