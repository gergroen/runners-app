using System.Globalization;
using System.Text.Json;
using RunnersApp.Core.Tracks;

namespace RunnersApp.Core.Weather;

public sealed class WeatherException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>
/// Adres en antwoord van Open-Meteo, een open weerdienst zonder sleutel. Die kiest zelf het model dat bij
/// de plek past, in Nederland dat van het KNMI. Neerslag is er daar per uur; fijner toont de app hem dus niet.
/// </summary>
public static class OpenMeteo
{
    /// <summary>Negen uur in kwartieren: zo blijft de verwachting zonder internet nog een paar uur bruikbaar.</summary>
    private const int Steps = 37;

    /// <summary>Net zo ver vooruit, en het uur dat net voorbij is.</summary>
    private const int Hours = 11;

    // Mist en aanvriezende mist, in de codes van de WMO.
    private static readonly HashSet<double> Fog = [45, 48];

    /// <summary>De plek zoals de weerdienst hem krijgt: op ongeveer een kilometer, want preciezer hoeft niet.</summary>
    public static TrackPoint Blur(TrackPoint point) => new(Math.Round(point.Latitude, 2), Math.Round(point.Longitude, 2));

    public static string Url(TrackPoint point)
    {
        var (latitude, longitude) = (Blur(point).Latitude, Blur(point).Longitude);
        return string.Create(
            CultureInfo.InvariantCulture,
            $"https://api.open-meteo.com/v1/forecast?latitude={latitude:0.##}&longitude={longitude:0.##}&minutely_15=temperature_2m,wind_speed_10m,wind_direction_10m&forecast_minutely_15={Steps}&hourly=precipitation,snowfall&forecast_hours={Hours}&wind_speed_unit=ms&timeformat=unixtime");
    }

    /// <summary>
    /// De komende twee weken in een keer, ook als het om een uur gaat: zo weet de weerdienst niet wanneer je loopt.
    /// </summary>
    public static string LongUrl(TrackPoint point)
    {
        var (latitude, longitude) = (Blur(point).Latitude, Blur(point).Longitude);
        return string.Create(
            CultureInfo.InvariantCulture,
            $"https://api.open-meteo.com/v1/forecast?latitude={latitude:0.##}&longitude={longitude:0.##}&hourly=temperature_2m,apparent_temperature,wind_speed_10m,wind_direction_10m,uv_index,weather_code,precipitation,snowfall&forecast_days={LongForecast.DaysAhead + 1}&wind_speed_unit=ms&timeformat=unixtime");
    }

    /// <exception cref="WeatherException">Het antwoord is onbruikbaar.</exception>
    public static WeatherForecast Read(ReadOnlyMemory<byte> json) => Read(json, root =>
    {
        var now = root.GetProperty("minutely_15");
        var (temperature, speed, direction) = (Numbers(now, "temperature_2m"), Numbers(now, "wind_speed_10m"), Numbers(now, "wind_direction_10m"));
        WeatherStep[] steps = [.. Times(now).Select((time, i) => new WeatherStep(time, temperature[i], new Wind(speed[i], direction[i])))];
        return new WeatherForecast(steps, PrecipitationPerHour(root.GetProperty("hourly")));
    });

    /// <exception cref="WeatherException">Het antwoord is onbruikbaar.</exception>
    public static LongForecast ReadLong(ReadOnlyMemory<byte> json) => Read(json, root =>
    {
        var hourly = root.GetProperty("hourly");
        var (temperature, feels) = (Numbers(hourly, "temperature_2m"), Numbers(hourly, "apparent_temperature"));
        var (speed, direction) = (Numbers(hourly, "wind_speed_10m"), Numbers(hourly, "wind_direction_10m"));
        var (uv, code) = (Numbers(hourly, "uv_index"), Numbers(hourly, "weather_code"));
        ForecastHour[] hours =
            [.. Times(hourly).Select((time, i) => new ForecastHour(time, temperature[i], feels[i], new Wind(speed[i], direction[i]), uv[i], Fog.Contains(code[i])))];
        return new LongForecast(hours, PrecipitationPerHour(hourly));
    });

    private static T Read<T>(ReadOnlyMemory<byte> json, Func<JsonElement, T> read)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            return read(document.RootElement);
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or KeyNotFoundException or FormatException or IndexOutOfRangeException or ArgumentOutOfRangeException)
        {
            throw new WeatherException("De weerdienst gaf een onverwacht antwoord.", e);
        }
    }

    // Het tijdstip bij een hoeveelheid is het eind van het uur.
    private static PrecipitationHour[] PrecipitationPerHour(JsonElement hourly)
    {
        var (water, snow) = (Numbers(hourly, "precipitation"), Numbers(hourly, "snowfall"));
        return [.. Times(hourly).Select((time, i) => new PrecipitationHour(time.AddHours(-1), new Precipitation(water[i], snow[i])))];
    }

    private static DateTimeOffset[] Times(JsonElement values)
    {
        DateTimeOffset[] times = [.. values.GetProperty("time").EnumerateArray().Select(t => DateTimeOffset.FromUnixTimeSeconds(t.GetInt64()))];
        return times.Length > 0 ? times : throw new FormatException("Geen tijden.");
    }

    private static double[] Numbers(JsonElement values, string name) =>
        [.. values.GetProperty(name).EnumerateArray().Select(v => v.GetDouble())];
}
