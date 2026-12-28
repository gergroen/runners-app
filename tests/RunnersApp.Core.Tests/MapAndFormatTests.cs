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
    [Theory]
    [InlineData(1, 312, 312, "1 kilometer. In 5 minuten 12.")]
    [InlineData(5, 300, 1_661, "5 kilometer. Laatste kilometer: 5 minuten. Totaal: 27 minuten 41.")]
    [InlineData(12, 61, 3_661, "12 kilometer. Laatste kilometer: 1 minuut 1. Totaal: 1 uur 1 minuut 1.")]
    public void Voice_says_the_time_in_full(int number, double last, double total, string expected) =>
        Assert.Equal(expected, Spoken.Kilometer(number, TimeSpan.FromSeconds(last), TimeSpan.FromSeconds(total)));

    [Theory]
    [InlineData(0, "0 seconden")]
    [InlineData(1, "1 seconde")]
    [InlineData(59.9, "59 seconden")]
    [InlineData(3_600, "1 uur")]
    public void Voice_says_short_times_too(double seconds, string expected) => Assert.Equal(expected, Spoken.Duration(TimeSpan.FromSeconds(seconds)));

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

public class MovingMapTests
{
    private static readonly MapWindow Drawn = MapWindow.Around(new TrackPoint(52.01, 4.29), 16, 390, 300);

    [Fact]
    public void Shifted_drawing_shows_every_point_where_it_belongs()
    {
        var now = Drawn.CenterOn(new TrackPoint(52.013, 4.284));
        var (x, y) = now.ShiftFrom(Drawn);
        var point = new TrackPoint(52.0125, 4.2851);

        var (drawnX, drawnY) = Drawn.Project(point);
        var (nowX, nowY) = now.Project(point);

        Assert.Equal(nowX, drawnX + x, 3);
        Assert.Equal(nowY, drawnY + y, 3);
        Assert.Equal((0, 0), Drawn.ShiftFrom(Drawn));
    }

    [Fact]
    public void Tiles_for_a_shifted_drawing_still_cover_the_view()
    {
        var now = Drawn.CenterOn(new TrackPoint(52.013, 4.284));
        var (x, y) = now.ShiftFrom(Drawn);
        var (size, tiles) = now.Tiles(drawn: Drawn);
        var (_, plain) = now.Tiles();

        Assert.Equal(plain.Select(t => (t.Zoom, t.X, t.Y)), tiles.Select(t => (t.Zoom, t.X, t.Y)));
        Assert.True(tiles.Min(t => t.Left) + x <= 0 && tiles.Max(t => t.Left) + size + x >= now.Width);
        Assert.True(tiles.Min(t => t.Top) + y <= 0 && tiles.Max(t => t.Top) + size + y >= now.Height);
    }

    [Fact]
    public void Line_in_pieces_joins_up()
    {
        var points = TestTracks.Straight(1_000, 300);

        var (first, second) = (Drawn.Path(points, 0, 40), Drawn.Path(points, 40, points.Count - 1));

        Assert.StartsWith("M", second, StringComparison.Ordinal);
        Assert.EndsWith(second[1..second.IndexOf('L', StringComparison.Ordinal)], first, StringComparison.Ordinal);
        Assert.Equal(1, second.Count(c => c == 'M'));
    }
}
