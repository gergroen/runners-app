namespace RunnersApp.Core.Weather;

public readonly record struct WeatherStep(DateTimeOffset Time, double Temperature, Wind Wind);

/// <summary>Wat er in een heel uur valt.</summary>
public readonly record struct PrecipitationHour(DateTimeOffset Start, Precipitation Amount)
{
    public DateTimeOffset End => Start.AddHours(1);
}

/// <summary>De verwachting voor een plek: temperatuur en wind per kwartier, neerslag per uur.</summary>
public sealed class WeatherForecast(IReadOnlyList<WeatherStep> steps, IReadOnlyList<PrecipitationHour> hours)
{
    /// <summary>Of er voor de hele periode cijfers zijn.</summary>
    public bool Covers(DateTimeOffset from, DateTimeOffset to) => hours[0].Start <= from && hours[^1].End >= to;

    /// <summary>De cijfers die het dichtst bij dit tijdstip liggen.</summary>
    public WeatherStep At(DateTimeOffset time) => steps.MinBy(s => (s.Time - time).Duration());

    /// <summary>De uren die helemaal of gedeeltelijk in een periode vallen.</summary>
    public IReadOnlyList<PrecipitationHour> Hours(DateTimeOffset from, DateTimeOffset to) =>
        [.. hours.Where(h => h.End > from && h.Start < to)];

    /// <inheritdoc cref="PrecipitationHours.Between"/>
    public Precipitation Between(DateTimeOffset from, DateTimeOffset to) => hours.Between(from, to);
}

public static class PrecipitationHours
{
    /// <summary>Wat er in een periode valt. Een uur dat er half in valt, telt voor de helft.</summary>
    public static Precipitation Between(this IEnumerable<PrecipitationHour> hours, DateTimeOffset from, DateTimeOffset to)
    {
        var (water, snow) = (0d, 0d);
        foreach (var hour in hours.Where(h => h.End > from && h.Start < to))
        {
            var part = ((hour.End < to ? hour.End : to) - (hour.Start > from ? hour.Start : from)).TotalHours;
            water += hour.Amount.WaterMillimeters * part;
            snow += hour.Amount.SnowCentimeters * part;
        }

        return new Precipitation(water, snow);
    }
}
