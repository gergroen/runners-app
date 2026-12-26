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

        var now = forecast.At(Start.AddMinutes(6));
        Assert.Equal(Start, now.Time);
        Assert.Equal(11.3, now.Temperature);
        Assert.Equal(new Wind(6.3, 221), now.Wind);
        Assert.Equal(Start.AddMinutes(15), forecast.At(Start.AddMinutes(8)).Time);
        Assert.True(forecast.Covers(Start, Start.AddHours(9)));
        Assert.False(forecast.Covers(Start, Start.AddHours(9).AddSeconds(1)));
    }

    [Theory]
    [InlineData("")]
    [InlineData("<html>")]
    [InlineData("{}")]
    [InlineData("[]")]
    [InlineData("""{"reason":"Latitude must be in range of -90 to 90°.","error":true}""")]
    [InlineData("""{"minutely_15":{"time":[],"temperature_2m":[],"wind_speed_10m":[],"wind_direction_10m":[],"precipitation":[],"snowfall":[]}}""")]
    [InlineData("""{"minutely_15":{"time":[1798274700],"temperature_2m":[],"wind_speed_10m":[],"wind_direction_10m":[],"precipitation":[],"snowfall":[]}}""")]
    [InlineData("""{"minutely_15":{"time":[1798274700],"temperature_2m":[null],"wind_speed_10m":[1],"wind_direction_10m":[1],"precipitation":[0],"snowfall":[0]}}""")]
    [InlineData("""{"minutely_15":{"time":[9223372036854775807],"temperature_2m":[1],"wind_speed_10m":[1],"wind_direction_10m":[1],"precipitation":[0],"snowfall":[0]}}""")]
    public void Unexpected_answers_are_reported(string json) =>
        Assert.Throws<WeatherException>(() => OpenMeteo.Read(WeatherFiles.Bytes(json)));

    [Fact]
    public void Rain_is_counted_from_now_and_not_per_clock_hour()
    {
        var forecast = Read(new Precipitation(2, 0), new Precipitation(4, 0), default, new Precipitation(0, 0));

        Assert.Equal(2, forecast.Between(Start, Start.AddHours(1)).WaterMillimeters, 6);

        // Na 6 minuten: 54 minuten van het eerste uur en 6 van het tweede.
        var hours = forecast.Hours(Start.AddMinutes(6), 6);
        Assert.Equal(6, hours.Count);
        Assert.Equal((2 * 0.9) + (4 * 0.1), hours[0].Precipitation.WaterMillimeters, 6);
        Assert.Equal(4 * 0.9, hours[1].Precipitation.WaterMillimeters, 6);
        Assert.True(hours[2].Precipitation.IsDry);
        Assert.Equal(Start.AddMinutes(6), hours[0].From);
        Assert.Equal(hours[0].To, hours[1].From);
        Assert.Equal(Start.AddMinutes(366), hours[^1].To);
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
