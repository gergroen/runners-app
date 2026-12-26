using RunnersApp.Core.Formatting;

namespace RunnersApp.Core.Weather;

/// <param name="Time">Het hele uur.</param>
/// <param name="Temperature">Temperatuur in graden.</param>
/// <param name="FeelsLike">Hoe koud het aanvoelt, met wind, vocht en zon erbij.</param>
/// <param name="Wind">De wind op dat moment.</param>
/// <param name="UvIndex">De zonkracht.</param>
/// <param name="IsFoggy">Of er mist verwacht wordt.</param>
public readonly record struct ForecastHour(DateTimeOffset Time, double Temperature, double FeelsLike, Wind Wind, double UvIndex, bool IsFoggy);

/// <summary>Het weer tijdens een loop: gemiddeld, met de hardste wind en alles wat er valt.</summary>
public sealed record RunWeather(double Temperature, double FeelsLike, Wind Wind, Precipitation Precipitation, double UvIndex, bool IsFoggy)
{
    /// <summary>Bijvoorbeeld: 11 °C, voelt als 7 °C, wind ZW 4 Bft, 0,5 mm regen.</summary>
    public string Describe()
    {
        var (temperature, feels) = (Dutch.Number(Temperature), Dutch.Number(FeelsLike));
        IEnumerable<string?> parts =
        [
            $"{temperature} °C",
            feels == temperature ? null : $"voelt als {feels} °C",
            Wind.Force == 0 ? "windstil" : $"wind {Wind.Direction} {Dutch.Number(Wind.Force)} Bft",
            IsFoggy ? "mist" : null,
            Precipitation.Describe(),
        ];
        return string.Join(", ", parts.Where(p => p is not null));
    }
}

/// <summary>De verwachting per uur voor de komende twee weken op een plek.</summary>
public sealed class LongForecast(IReadOnlyList<ForecastHour> hours, IReadOnlyList<PrecipitationHour> precipitation)
{
    /// <summary>Zoveel dagen vooruit is er voor elk uur een verwachting.</summary>
    public const int DaysAhead = 13;

    private static readonly TimeSpan HalfHour = TimeSpan.FromMinutes(30);

    /// <summary>Vanaf welke dag er een verwachting is voor een loop die dan klaar is.</summary>
    public static DateOnly AvailableFrom(DateTimeOffset endsAt) => DateOnly.FromDateTime(endsAt.UtcDateTime.AddHours(1)).AddDays(-DaysAhead);

    public bool Covers(DateTimeOffset from, DateTimeOffset to) => precipitation[0].Start <= from && hours[^1].Time >= to;

    /// <summary>Het weer in een periode, of <c>null</c> als de verwachting niet zo ver gaat.</summary>
    public RunWeather? During(DateTimeOffset from, DateTimeOffset to)
    {
        if (!Covers(from, to))
        {
            return null;
        }

        var near = hours.Where(h => h.Time >= from - HalfHour && h.Time <= to + HalfHour).ToList();
        return new RunWeather(
            near.Average(h => h.Temperature),
            near.Average(h => h.FeelsLike),
            near.MaxBy(h => h.Wind.MetersPerSecond).Wind,
            precipitation.Between(from, to),
            near.Max(h => h.UvIndex),
            near.Any(h => h.IsFoggy));
    }
}
