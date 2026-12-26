using RunnersApp.Core.Formatting;
using RunnersApp.Core.Tracks;

namespace RunnersApp.Core.Tests;

public class MapViewTests
{
    [Fact]
    public void Route_fits_inside_the_view_and_tiles_cover_it()
    {
        var points = TestTracks.Straight(5_000, 300);
        points.Add(points[^1] with { Longitude = 4.4 });

        var view = MapView.Fit(new Track(points), 640, 400);

        Assert.All(view.Points, p =>
        {
            Assert.InRange(p.Position.X, 0, view.Width);
            Assert.InRange(p.Position.Y, 0, view.Height);
        });
        var tiles = view.Tiles().ToList();
        Assert.InRange(tiles.Count, 1, 20);
        Assert.True(tiles.Min(t => t.Left) <= 0 && tiles.Min(t => t.Top) <= 0);
        Assert.True(tiles.Max(t => t.Left) + MapView.TileSize >= view.Width);
        Assert.True(tiles.Max(t => t.Top) + MapView.TileSize >= view.Height);
        Assert.True(view.InNetherlands);
    }

    [Fact]
    public void Tile_numbers_match_the_public_scheme()
    {
        // Den Haag op zoom 10 is tegel 524/337 in het gangbare XYZ-schema.
        var track = new Track([new(52.08, 4.25), new(52.08, 4.65)]);
        var view = MapView.Fit(track, 340, 340);

        Assert.Equal(10, view.Zoom);
        Assert.Contains(view.Tiles(), t => t is { X: 524, Y: 337 });
    }

    [Fact]
    public void Outside_the_netherlands_has_no_background() =>
        Assert.False(MapView.Fit(new Track([new(48.85, 2.35), new(48.86, 2.36)]), 640, 400).InNetherlands);

    [Fact]
    public void Empty_track_gives_an_empty_map() =>
        Assert.Empty(MapView.Fit(new Track([]), 640, 400).Points);
}

public class DutchTests
{
    [Fact]
    public void Formats_the_dutch_way()
    {
        Assert.Equal("1.234,50 km", Dutch.Kilometers(1_234_500));
        Assert.Equal("9,99 km", Dutch.Kilometers(9_996));
        Assert.Equal("10,00 km", Dutch.Kilometers(10_000));
        Assert.Equal("1:02:03", Dutch.Duration(new TimeSpan(1, 2, 3)));
        Assert.Equal("27:05", Dutch.Duration(new TimeSpan(0, 27, 5)));
        Assert.Equal("125:00:00", Dutch.Duration(TimeSpan.FromHours(125)));
        Assert.Equal("5:31", Dutch.Duration(TimeSpan.FromSeconds(331.6)));
        Assert.Equal("5:31 /km", Dutch.Pace(TimeSpan.FromSeconds(331.6)));
        Assert.Equal("5:32 /km", Dutch.Pace(TimeSpan.FromSeconds(331.9999)));
        Assert.Equal("–", Dutch.Pace(null));
        Assert.Equal("0", Dutch.Number(-0.3));
        Assert.Equal("-1", Dutch.Number(-0.7));
        Assert.Equal("vr 25 dec 2026", Dutch.Date(new DateOnly(2026, 12, 25)));
        Assert.Equal(53, Dutch.WeekNumber(new DateOnly(2027, 1, 1)));
    }

    [Theory]
    [InlineData("1:02:03", 3723)]
    [InlineData("27:05", 1625)]
    [InlineData("90", 5400)]
    [InlineData(" 90:00 ", 5400)]
    public void Reads_durations(string text, int seconds)
    {
        Assert.True(Dutch.TryParseDuration(text, out var duration));
        Assert.Equal(seconds, duration.TotalSeconds);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("0")]
    [InlineData("5:75")]
    [InlineData("-5")]
    [InlineData("1:2:3:4")]
    [InlineData("vijf")]
    public void Refuses_other_durations(string? text) => Assert.False(Dutch.TryParseDuration(text, out _));

    [Theory]
    [InlineData("10", "10:00")]
    [InlineData("1.30", "1:30")]
    [InlineData(" 1,30 ", "1:30")]
    [InlineData("1.30.00", "1:30:00")]
    [InlineData("90", "1:30:00")]
    [InlineData("4:59", "4:59")]
    [InlineData("1,5", "1,5")]
    [InlineData("1.75", "1.75")]
    [InlineData("0", "0")]
    [InlineData("vijf", "vijf")]
    [InlineData("", "")]
    [InlineData(null, null)]
    public void Completes_a_time_typed_without_a_colon(string? typed, string? expected) => Assert.Equal(expected, Dutch.CompleteDuration(typed));

    [Fact]
    public void List_dates_leave_out_this_year()
    {
        var today = new DateOnly(2026, 12, 26);
        Assert.Equal("vr 25 dec", Dutch.Date(new DateOnly(2026, 12, 25), today));
        Assert.Equal("vr 1 jan 2027", Dutch.Date(new DateOnly(2027, 1, 1), today));
    }

    [Theory]
    [InlineData("5:31", true)]
    [InlineData("2:00", true)]
    [InlineData("20:00", true)]
    [InlineData("1:59", false)]
    [InlineData("20:01", false)]
    [InlineData("", false)]
    public void Reads_only_paces_a_runner_can_have(string text, bool isPace) => Assert.Equal(isPace, Dutch.TryParsePace(text, out _));

    [Theory]
    [InlineData("10,5", 10.5)]
    [InlineData("10.5", 10.5)]
    public void Reads_both_decimal_signs(string text, double expected)
    {
        Assert.True(Dutch.TryParseNumber(text, out var value));
        Assert.Equal(expected, value);
    }
}
