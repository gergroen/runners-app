using System.Text.RegularExpressions;
using RunnersApp.Core.Tracks;
using RunnersApp.Core.Weather;

namespace RunnersApp.Core.Tests;

public class WeatherTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 26, 8, 45, 0, TimeSpan.Zero);

    [Fact]
    public void Request_holds_only_a_rough_place()
    {
        var url = OpenMeteo.Url(new TrackPoint(52.358467, -4.868912, 3, Start));

        Assert.StartsWith("https://api.open-meteo.com/v1/forecast?latitude=52.36&longitude=-4.87&", url, StringComparison.Ordinal);
        Assert.DoesNotContain("52.358", url, StringComparison.Ordinal);
    }

    [Fact]
    public void Forecast_is_read()
    {
        var forecast = Read(new Precipitation(1.2, 0));

        Assert.Equal(new WeatherStep(Start, 11.3, new Wind(6.3, 221)), forecast.At(Start.AddMinutes(6)));
        Assert.Equal(Start.AddMinutes(15), forecast.At(Start.AddMinutes(8)).Time);

        var end = new DateTimeOffset(2026, 12, 26, 18, 0, 0, TimeSpan.Zero);
        Assert.True(forecast.Covers(Start, end));
        Assert.False(forecast.Covers(Start, end.AddSeconds(1)));
        Assert.False(forecast.Covers(Start.AddHours(-2), end));
    }

    [Theory]
    [InlineData("")]
    [InlineData("<html>")]
    [InlineData("{}")]
    [InlineData("[]")]
    [InlineData("""{"reason":"Latitude must be in range of -90 to 90°.","error":true}""")]
    [InlineData("""{"minutely_15":{"time":[],"temperature_2m":[],"wind_speed_10m":[],"wind_direction_10m":[]},"hourly":{"time":[],"precipitation":[],"snowfall":[]}}""")]
    public void Unexpected_answers_are_reported(string json) =>
        Assert.Throws<WeatherException>(() => OpenMeteo.Read(WeatherFiles.Bytes(json)));

    [Theory]
    [InlineData(@"""temperature_2m"":\[[^,]+", @"""temperature_2m"":[null")]
    [InlineData(@"""wind_speed_10m"":\[[^\]]+", @"""wind_speed_10m"":[1")]
    [InlineData(@"""precipitation"":\[[^,]+", @"""precipitation"":[null")]
    [InlineData(@"""snowfall"":\[[^\]]+", @"""snowfall"":[0")]
    [InlineData(@"""time"":\[[^,]+", @"""time"":[9223372036854775807")]
    [InlineData(@"""hourly""", @"""daily""")]
    public void Incomplete_answers_are_reported(string part, string replacement)
    {
        var json = WeatherFiles.Forecast(Start);
        var broken = Regex.Replace(json, part, replacement);

        Assert.NotEqual(json, broken);
        Assert.Throws<WeatherException>(() => OpenMeteo.Read(WeatherFiles.Bytes(broken)));
    }

    [Fact]
    public void Rain_is_counted_from_now_and_not_per_clock_hour()
    {
        var forecast = Read(new Precipitation(2, 0), new Precipitation(4, 0));

        // Om 8:45: nog een kwartier van het eerste uur, en drie kwartier van het tweede.
        Assert.Equal((2 * 0.25) + (4 * 0.75), forecast.Between(Start, Start.AddHours(1)).WaterMillimeters, 6);
        Assert.Equal((2 * 0.25) + 4, forecast.Between(Start, Start.AddHours(6)).WaterMillimeters, 6);
        Assert.True(forecast.Between(Start.AddHours(2), Start.AddHours(8)).IsDry);
    }

    [Fact]
    public void Hours_cover_the_whole_period()
    {
        var forecast = Read(new Precipitation(2, 0), new Precipitation(4, 0));

        // Het uur van nu is al begonnen, en het laatste loopt nog even door.
        var hours = forecast.Hours(Start, Start.AddHours(6));
        Assert.Equal([2, 4, 0, 0, 0, 0, 0], hours.Select(h => h.Amount.WaterMillimeters));
        Assert.Equal(Start.AddMinutes(-45), hours[0].Start);
        Assert.Equal(Start.AddMinutes(375), hours[^1].End);
        Assert.Equal(6, forecast.Hours(hours[1].Start, hours[^1].End).Count);
    }

    [Theory]
    [InlineData(0, 0, "droog")]
    [InlineData(1.44, 0, "1,4 mm regen")]
    [InlineData(0.04, 0, "minder dan 0,1 mm regen")]
    [InlineData(0.06, 0, "0,1 mm regen")]
    [InlineData(1, 0.7, "0,7 cm sneeuw")]
    [InlineData(1.03, 0.7, "0,7 cm sneeuw")]
    [InlineData(1.5, 0.7, "0,5 mm regen en 0,7 cm sneeuw")]
    [InlineData(12, 0, "12,0 mm regen")]
    public void Precipitation_is_described(double water, double snow, string expected) =>
        Assert.Equal(expected, new Precipitation(water, snow).Describe());

    [Theory]
    [InlineData(0, "0 mm")]
    [InlineData(0.01, "<0,1 mm")]
    [InlineData(0.6, "0,6 mm")]
    public void Amount_is_never_zero_when_something_falls(double value, string expected) =>
        Assert.Equal(expected, Precipitation.Amount(value, "mm"));

    [Theory]
    [InlineData(0.2, 90, "windstil")]
    [InlineData(0.3, 0, "wind uit het noorden, kracht 1 (zwak)")]
    [InlineData(3.4, 359, "wind uit het noorden, kracht 3 (matig)")]
    [InlineData(6.3, 221, "wind uit het zuidwesten, kracht 4 (matig)")]
    [InlineData(8, 90, "wind uit het oosten, kracht 5 (vrij krachtig)")]
    [InlineData(20.8, 292.5, "wind uit het noordwesten, kracht 9 (storm)")]
    [InlineData(40, 180, "wind uit het zuiden, kracht 12 (orkaan)")]
    public void Wind_is_described(double speed, double degrees, string expected) =>
        Assert.Equal(expected, new Wind(speed, degrees).Describe());

    [Fact]
    public void Maps_keep_room_for_the_weather_below_the_route()
    {
        const double room = 100;
        var track = new Track([new(52.36, 4.85), new(52.38, 4.87), new(52.35, 4.88)]);

        var view = MapView.Fit(track, 640, 400, bottom: room);
        Assert.InRange(view.Points.Max(p => p.Position.Y), 0, view.Height - room - 24 + 0.01);
        Assert.InRange(view.Points.Min(p => p.Position.Y), 24 - 0.01, view.Height);

        var window = MapWindow.Fit(track.Points, 358, 400, bottom: room);
        var heights = track.Points.Select(p => window.Project(p).Y).ToList();
        Assert.InRange(heights.Max(), 0, 400 - room - 40 + 0.01);
        Assert.InRange(heights.Min(), 40 - 0.01, 400);
    }

    private static WeatherForecast Read(params Precipitation[] hours) => OpenMeteo.Read(WeatherFiles.Bytes(WeatherFiles.Forecast(Start, hours)));
}
