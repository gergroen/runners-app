using System.Globalization;
using System.Text.Json;
using RunnersApp.Core.Tracks;

namespace RunnersApp.Core.Weather;

public sealed class WeatherException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>
/// Adres en antwoord van Open-Meteo, een open weerdienst zonder sleutel. In Nederland gebruikt die
/// het model van het KNMI. Dat geeft de neerslag per uur; Open-Meteo verdeelt die over de kwartieren.
/// </summary>
public static class OpenMeteo
{
    /// <summary>Negen uur: zo blijft er zonder internet nog een paar uur een volledige verwachting over.</summary>
    private const int Steps = 37;

    /// <summary>De plek zoals de weerdienst hem krijgt: op ongeveer een kilometer, want preciezer hoeft niet.</summary>
    public static TrackPoint Blur(TrackPoint point) => new(Math.Round(point.Latitude, 2), Math.Round(point.Longitude, 2));

    public static string Url(TrackPoint point)
    {
        var (latitude, longitude) = (Blur(point).Latitude, Blur(point).Longitude);
        return string.Create(
            CultureInfo.InvariantCulture,
            $"https://api.open-meteo.com/v1/forecast?latitude={latitude:0.##}&longitude={longitude:0.##}&minutely_15=temperature_2m,wind_speed_10m,wind_direction_10m,precipitation,snowfall&forecast_minutely_15={Steps}&wind_speed_unit=ms&timeformat=unixtime");
    }

    /// <exception cref="WeatherException">Het antwoord is onbruikbaar.</exception>
    public static WeatherForecast Read(ReadOnlyMemory<byte> json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            var values = document.RootElement.GetProperty("minutely_15");
            var times = values.GetProperty("time");
            var (temperature, speed, direction) = (Numbers("temperature_2m"), Numbers("wind_speed_10m"), Numbers("wind_direction_10m"));
            var (water, snow) = (Numbers("precipitation"), Numbers("snowfall"));
            WeatherStep[] steps =
            [
                .. times.EnumerateArray().Select((time, i) => new WeatherStep(
                    DateTimeOffset.FromUnixTimeSeconds(time.GetInt64()),
                    temperature[i],
                    new Wind(speed[i], direction[i]),
                    new Precipitation(water[i], snow[i]))),
            ];
            return steps.Length > 0 ? new WeatherForecast(steps) : throw new FormatException("Geen tijden.");

            double[] Numbers(string name) => [.. values.GetProperty(name).EnumerateArray().Select(v => v.GetDouble())];
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or KeyNotFoundException or FormatException or IndexOutOfRangeException or ArgumentOutOfRangeException)
        {
            throw new WeatherException("De weerdienst gaf een onverwacht antwoord.", e);
        }
    }
}
