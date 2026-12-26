using System.Globalization;
using System.Text;
using RunnersApp.Core.Weather;

namespace RunnersApp.Core.Tests;

/// <summary>Antwoorden zoals Open-Meteo ze geeft.</summary>
public static class WeatherFiles
{
    /// <param name="start">Het kwartier waarin de verwachting is opgevraagd.</param>
    /// <param name="hours">De neerslag per uur vanaf <paramref name="start"/>; daarna is het droog.</param>
    public static string Forecast(DateTimeOffset start, params Precipitation[] hours)
    {
        const int count = 37;
        string List(Func<int, double> value) =>
            string.Join(',', Enumerable.Range(0, count).Select(i => value(i).ToString("0.######", CultureInfo.InvariantCulture)));

        // De eerste waarde gaat over het kwartier dat net voorbij is.
        Precipitation Quarter(int i) => i > 0 && (i - 1) / 4 < hours.Length ? hours[(i - 1) / 4] : default;
        return $$"""
            {"latitude":52.01,"longitude":4.29,"utc_offset_seconds":0,"minutely_15":{
            "time":[{{List(i => start.ToUnixTimeSeconds() + (i * 900))}}],
            "temperature_2m":[{{List(i => 11.3 - (i * 0.1))}}],
            "wind_speed_10m":[{{List(_ => 6.3)}}],
            "wind_direction_10m":[{{List(_ => 221)}}],
            "precipitation":[{{List(i => Quarter(i).WaterMillimeters / 4)}}],
            "snowfall":[{{List(i => Quarter(i).SnowCentimeters / 4)}}]
            }
            }
            """;
    }

    public static byte[] Bytes(string text) => Encoding.UTF8.GetBytes(text);
}
