using RunnersApp.Core.Routes;
using RunnersApp.Core.Tracks;

namespace RunnersApp.Core.Tests;

public class OfflineAreaTests
{
    private static readonly OfflineArea Delft = new()
    {
        Id = Guid.NewGuid(),
        Name = "Omgeving Delft",
        Latitude = 52.011,
        Longitude = 4.357,
        SavedOn = new DateOnly(2026, 12, 25),
    };

    [Fact]
    public void Area_is_ten_by_ten_kilometers_and_its_tiles_cover_all_of_it()
    {
        var (southWest, northEast) = (Delft.SouthWest, Delft.NorthEast);
        Assert.Equal(OfflineArea.SizeMeters, Geo.Distance(southWest, southWest with { Latitude = northEast.Latitude }), 10.0);
        Assert.Equal(OfflineArea.SizeMeters, Geo.Distance(southWest, southWest with { Longitude = northEast.Longitude }), 20.0);

        var paths = Delft.PathTiles();
        Assert.Equal(paths.Count, paths.Distinct().Count());
        Assert.Contains(PathTile.At(southWest), paths);
        Assert.Contains(PathTile.At(northEast), paths);
        Assert.Contains(PathTile.At(new TrackPoint(52.011, 4.357)), paths);

        // Elke stap verder weg erbij, zodat ook uitgezoomd de kaart er is.
        var images = Delft.MapTiles();
        Assert.Equal(paths, images.Where(t => t.Zoom == OfflineArea.MaxZoom).Select(t => new PathTile(t.X, t.Y)));
        Assert.Equal([10, 11, 12, 13, 14, 15], images.Select(t => t.Zoom).Distinct());
        Assert.InRange(images.Count, 200, 400);
    }

    [Fact]
    public void Zooming_in_further_enlarges_the_stored_tiles()
    {
        var window = MapWindow.Around(new TrackPoint(52.011, 4.357), 17, 390, 450);

        var (sharp, _) = window.Tiles();
        var (size, tiles) = window.Tiles(maxZoom: OfflineArea.MaxZoom);

        Assert.Equal(4 * sharp, size, 0.001);
        Assert.All(tiles, t => Assert.Contains(new PathTile(t.X, t.Y), Delft.PathTiles()));
        Assert.True(tiles.Min(t => t.Left) <= 0 && tiles.Max(t => t.Left) + size >= 390);
    }

    [Fact]
    public void Stored_paths_come_back_the_same()
    {
        PathSegment[] paths =
        [
            new("a/1", PathKind.Footpath, [new(52.011234, 4.357891), new(52.011999, 4.358001)]),
            new("b", PathKind.MainRoad, [new(52, 4), new(52.000001, 4.000001), new(51.9, 4.1)]),
        ];

        var read = PathCodec.Decode(PathCodec.Encode(paths))!;

        Assert.Equal(paths.Select(p => (p.Id, p.Kind)), read.Select(p => (p.Id, p.Kind)));
        Assert.Equal(paths.SelectMany(p => p.Points), read.SelectMany(p => p.Points));
        Assert.Empty(PathCodec.Decode(PathCodec.Encode([]))!);
    }

    [Fact]
    public void Stored_paths_of_another_version_are_fetched_again_and_damage_is_noticed()
    {
        Assert.Null(PathCodec.Decode("paden 0\n0\ta\tx"));
        Assert.Null(PathCodec.Decode(""));
        var text = PathCodec.Encode([new("a", PathKind.Street, [new(52, 4), new(52.1, 4)])]);
        Assert.Throws<FormatException>(() => PathCodec.Decode(text.Replace("\n2", "\n9", StringComparison.Ordinal)));
        Assert.Throws<FormatException>(() => PathCodec.Decode(text + "\nonzin"));
    }
}
