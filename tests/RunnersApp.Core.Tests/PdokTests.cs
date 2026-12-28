using RunnersApp.Core.Routes;
using RunnersApp.Core.Sharing;
using RunnersApp.Core.Tracks;

namespace RunnersApp.Core.Tests;

public class PdokTests
{
    [Fact]
    public void Map_is_in_color_and_the_gray_one_only_differs_in_its_layer()
    {
        var tile = MapView.Fit(new Track(TestTracks.Straight(1_000, 300)), 640, 400).Tiles().First();
        var place = $"EPSG:3857/{tile.Zoom}/{tile.X}/{tile.Y}";

        Assert.Equal($"https://service.pdok.nl/brt/achtergrondkaart/wmts/v2_0/standaard/{place}.png", Pdok.MapUrl(tile, aerial: false));
        Assert.Equal($"https://service.pdok.nl/hwh/luchtfotorgb/wmts/v1_0/Actueel_orthoHR/{place}.jpeg", Pdok.MapUrl(tile, aerial: true));

        // De service worker wisselt alleen dit ene woord om een oude bewaarde kaart te vinden.
        Assert.Equal(Pdok.MapUrl(tile, aerial: false).Replace("/standaard/", "/grijs/", StringComparison.Ordinal), Pdok.GrayMapUrl(tile));
    }

    [Fact]
    public void Next_page_is_only_followed_at_the_same_source()
    {
        const string source = "https://api.pdok.nl/kadaster/brt-top10nl/ogc/v1/collections/wegdeel_hartlijn/items?cursor=abc";

        Assert.Equal(source, Pdok.ReadPaths(PdokFiles.Bytes(PdokFiles.Paths(source))).Next);
        Assert.Null(Pdok.ReadPaths(PdokFiles.Bytes(PdokFiles.Paths("https://example.com/items?cursor=abc"))).Next);
        Assert.Null(Pdok.ReadPaths(PdokFiles.Bytes(PdokFiles.Paths())).Next);
    }

    [Theory]
    [InlineData("")]
    [InlineData("<html>")]
    [InlineData("{}")]
    [InlineData("""{"features":[{"properties":{},"geometry":null}]}""")]
    [InlineData("""{"features":[{"properties":{},"geometry":{"type":"LineString","coordinates":[[4]]}}]}""")]
    public void Unexpected_answers_are_reported(string json)
    {
        Assert.Throws<MapServiceException>(() => Pdok.ReadPaths(PdokFiles.Bytes(json)));
        Assert.Throws<MapServiceException>(() => Pdok.ReadPlaces(PdokFiles.Bytes(json)));
        Assert.Throws<MapServiceException>(() => ElevationGrid.Read(PdokFiles.Bytes(json)));
    }

    [Fact]
    public void Places_have_a_name_and_a_position()
    {
        var place = Assert.Single(Pdok.ReadPlaces(PdokFiles.Bytes(PdokFiles.Place("Dorpsstraat, Den Hoorn", 52.0107, 4.2967))));

        Assert.Equal("Dorpsstraat, Den Hoorn", place.Name);
        Assert.Equal(52.0107, place.Position.Latitude);
        Assert.Equal(4.2967, place.Position.Longitude);
        Assert.True(place.IsExact);
    }

    [Fact]
    public void Place_that_is_listed_twice_shows_once()
    {
        var json = PdokFiles.Place("Vondelpark, Amsterdam", 52.358, 4.868);
        var document = json[(json.IndexOf('[', StringComparison.Ordinal) + 1)..json.IndexOf(']', StringComparison.Ordinal)];

        Assert.Single(Pdok.ReadPlaces(PdokFiles.Bytes(json.Replace(document, $"{document},{document}", StringComparison.Ordinal))));
    }

    [Fact]
    public void Requests_describe_the_area()
    {
        var tile = PathTile.At(new TrackPoint(52.37, 4.89));
        var (west, south, east, north) = tile.Bounds;
        Assert.InRange(4.89, west, east);
        Assert.InRange(52.37, south, north);
        Assert.InRange(Geo.Distance(new TrackPoint(south, west), new TrackPoint(south, east)), 700, 800);
        Assert.Matches(@"&bbox=4\.\d+,52\.\d+,4\.\d+,52\.\d+$", Pdok.PathsUrl(tile));
        Assert.EndsWith("&q=Den%20Hoorn%20%26%20omstreken", Pdok.PlacesUrl("Den Hoorn & omstreken"), StringComparison.Ordinal);

        // Een lange route blijft een klein bestand.
        Assert.EndsWith("&SCALESIZE=x(500),y(500)", Pdok.HeightsUrl(new Track([new(51, 4), new(52, 5)])), StringComparison.Ordinal);
    }

    [Fact]
    public void Heights_follow_the_terrain_and_bridge_the_gaps()
    {
        // Een helling van 1 meter per vakje naar het oosten, met water in de kolommen 10 tot en met 14.
        const double cell = 0.0005;
        var grid = ElevationGrid.Read(PdokFiles.Heights(40, 11, 5.0, 51.0, cell, (column, _) => column is >= 10 and < 15 ? null : 100 + column));
        TrackPoint At(double column) => new(51.0 - (5.5 * cell), 5.0 + ((column + 0.5) * cell));

        Assert.Equal(105, grid.At(At(5))!.Value, 0.01);
        Assert.Null(grid.At(At(12)));
        Assert.Null(grid.At(new TrackPoint(52, 5)));

        var track = grid.AddTo(new Track([At(2), At(30)]))!;
        Assert.True(track.HasElevation);
        Assert.Equal(102, track.Points[0].Elevation!.Value, 0.1);
        Assert.Equal(130, track.Points[^1].Elevation!.Value, 0.1);
        Assert.Equal(28, track.ElevationGainMeters, 3.0);
        Assert.Equal(112, track.PointAt(track.DistanceMeters * 10 / 28).Elevation!.Value, 1.0);
        Assert.Null(grid.AddTo(new Track([new(52, 5), new(52.01, 5)])));
    }

    [Fact]
    public void Map_window_keeps_the_finger_on_the_same_spot()
    {
        var window = MapWindow.Around(new TrackPoint(52.0107, 4.2967), 15, 390, 450);
        var spot = window.Unproject(100, 80);

        var (x, y) = window.Transform(1.7, 30, -25).Project(spot);
        Assert.Equal((100 * 1.7) + 30, x, 0.01);
        Assert.Equal((80 * 1.7) - 25, y, 0.01);

        (x, y) = window.ZoomTo(16, 100, 80).Project(spot);
        Assert.Equal(100, x, 0.01);
        Assert.Equal(80, y, 0.01);
        Assert.Equal(MapWindow.MaxZoom, window.ZoomTo(40, 0, 0).Zoom);
        Assert.Equal(2.94, window.MetersPerPixel, 0.01);
    }

    [Fact]
    public void Map_window_fits_a_route_and_covers_the_screen_with_tiles()
    {
        var track = new Track(TestTracks.Straight(5_000, 1_500));
        var window = MapWindow.Fit(track.Points, 390, 450);

        Assert.All(track.Points, p =>
        {
            var (x, y) = window.Project(p);
            Assert.InRange(x, 39, 351);
            Assert.InRange(y, 39, 411);
        });

        var (size, tiles) = window.Tiles();
        Assert.InRange(size, 181, 363);
        Assert.True(tiles.Min(t => t.Left) <= 0 && tiles.Max(t => t.Left) + size >= 390);
        Assert.True(tiles.Min(t => t.Top) <= 0 && tiles.Max(t => t.Top) + size >= 450);
        Assert.InRange(tiles.Count, 4, 16);

        // Vijf kilometer op een telefoonscherm hoeft geen duizend punten te zijn.
        Assert.InRange(window.Path(track.Points).Count(c => c is 'M' or 'L'), 2, 400);
        Assert.Equal(MapWindow.MinZoom, MapWindow.Fit([], 390, 450).Zoom);
    }

    [Fact]
    public void Shared_route_keeps_start_and_finish()
    {
        var track = new Track(TestTracks.Straight(5_000, 1_500));

        Assert.True(ShareCodec.TryDecode(ShareCodec.Encode(ShareCard.ForRoute("Rondje plas", track)), out var card));

        var route = TrackCodec.Decode(card.Route!);
        Assert.Equal("Route", card.Kind);
        Assert.Equal(track.DistanceMeters, route.DistanceMeters, 5.0);
        Assert.Equal(0, Geo.Distance(track.Points[0], route.Points[0]), 1.5);
    }
}
