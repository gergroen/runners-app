using RunnersApp.Core.Tracks;

namespace RunnersApp.Core.Planning;

/// <summary>
/// Waar de zon staat, uitgerekend met de korte formules uit de Astronomical Almanac. Goed op ongeveer een
/// minuut, en zonder internet.
/// </summary>
public static class Sun
{
    /// <summary>Zonsopkomst en zonsondergang: de bovenrand raakt de horizon, met de breking van het licht erbij.</summary>
    public const double Horizon = -0.833;

    /// <summary>Hieronder is de schemer voorbij en is het donker.</summary>
    public const double Dark = -6;

    private static readonly DateTimeOffset Epoch = new(2000, 1, 1, 12, 0, 0, TimeSpan.Zero);
    private static readonly TimeSpan Step = TimeSpan.FromMinutes(5);

    /// <summary>Hoe hoog de zon staat, in graden boven de horizon.</summary>
    public static double Height(TrackPoint place, DateTimeOffset time)
    {
        var days = (time - Epoch).TotalDays;
        var anomaly = double.DegreesToRadians(357.528 + (0.9856003 * days));
        var longitude = double.DegreesToRadians(280.460 + (0.9856474 * days) + (1.915 * Math.Sin(anomaly)) + (0.020 * Math.Sin(2 * anomaly)));
        var tilt = double.DegreesToRadians(23.439 - (0.0000004 * days));
        var ascension = Math.Atan2(Math.Cos(tilt) * Math.Sin(longitude), Math.Cos(longitude));
        var declination = Math.Asin(Math.Sin(tilt) * Math.Sin(longitude));
        var turned = double.DegreesToRadians((15 * (18.697374558 + (24.06570982441908 * days))) + place.Longitude) - ascension;
        var latitude = double.DegreesToRadians(place.Latitude);
        return double.RadiansToDegrees(Math.Asin(
            (Math.Sin(latitude) * Math.Sin(declination)) + (Math.Cos(latitude) * Math.Cos(declination) * Math.Cos(turned))));
    }

    /// <summary>Het laagste punt van de zon in een periode.</summary>
    public static double Lowest(TrackPoint place, DateTimeOffset from, DateTimeOffset to) =>
        Moments(from, to).Min(t => Height(place, t));

    /// <summary>Wanneer de zon in een periode voor het eerst door een hoogte gaat, of <c>null</c> als dat niet gebeurt.</summary>
    public static DateTimeOffset? Crossing(TrackPoint place, DateTimeOffset from, DateTimeOffset to, double height, bool rising)
    {
        foreach (var (before, after) in Moments(from, to).Zip(Moments(from, to).Skip(1)))
        {
            if (IsAbove(before) == rising || IsAbove(after) != rising)
            {
                continue;
            }

            var (low, high) = (before, after);
            while (high - low > TimeSpan.FromSeconds(1))
            {
                var middle = low + ((high - low) / 2);
                (low, high) = IsAbove(middle) == rising ? (low, middle) : (middle, high);
            }

            return high;
        }

        return null;

        bool IsAbove(DateTimeOffset time) => Height(place, time) >= height;
    }

    /// <summary>Zonsopkomst en zonsondergang op de dag van een tijdstip. In het hoge noorden zijn die er niet altijd.</summary>
    public static (DateTimeOffset? Rise, DateTimeOffset? Set) Day(TrackPoint place, DateTimeOffset time)
    {
        var midnight = new DateTimeOffset(time.Date, time.Offset);
        return (Crossing(place, midnight, midnight.AddDays(1), Horizon, rising: true), Crossing(place, midnight, midnight.AddDays(1), Horizon, rising: false));
    }

    private static IEnumerable<DateTimeOffset> Moments(DateTimeOffset from, DateTimeOffset to)
    {
        for (var time = from; time < to; time += Step)
        {
            yield return time;
        }

        yield return to;
    }
}
