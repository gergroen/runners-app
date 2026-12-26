using System.Globalization;
using System.Text;
using RunnersApp.Core.Weather;

namespace RunnersApp.Core.Tests;

/// <summary>Antwoorden zoals Open-Meteo ze geeft.</summary>
public static class WeatherFiles
{
    /// <param name="now">Het moment van opvragen.</param>
    /// <param name="hours">De neerslag per heel uur, te beginnen met het uur van nu; daarna is het droog.</param>
    public static string Forecast(DateTimeOffset now, params Precipitation[] hours)
    {
        const int quarter = 900;
        var seconds = now.ToUnixTimeSeconds();
        string List(int count, Func<int, double> value) =>
            string.Join(',', Enumerable.Range(0, count).Select(i => value(i).ToString("0.######", CultureInfo.InvariantCulture)));
        string Quarters(Func<int, double> value) => List(37, value);

        // De eerste waarde gaat over het uur dat voorbij is; die mag nergens in meetellen.
        string Hours(Func<Precipitation, double> value) =>
            List(11, i => i == 0 ? 50 : i <= hours.Length ? value(hours[i - 1]) : 0);

        return $$"""
            {"latitude":52.01,"longitude":4.29,"utc_offset_seconds":0,"minutely_15":{
            "time":[{{Quarters(i => (seconds / quarter * quarter) + (i * quarter))}}],
            "temperature_2m":[{{Quarters(i => 11.3 - (i * 0.1))}}],
            "wind_speed_10m":[{{Quarters(_ => 6.3)}}],
            "wind_direction_10m":[{{Quarters(_ => 221)}}]
            },"hourly":{
            "time":[{{List(11, i => (seconds / 3600 * 3600) + (i * 3600))}}],
            "precipitation":[{{Hours(h => h.WaterMillimeters)}}],
            "snowfall":[{{Hours(h => h.SnowCentimeters)}}]
            }
            }
            """;
    }

    public static byte[] Bytes(string text) => Encoding.UTF8.GetBytes(text);
}
