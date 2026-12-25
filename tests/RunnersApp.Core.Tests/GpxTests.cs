using RunnersApp.Core.Tracks;

namespace RunnersApp.Core.Tests;

public class GpxTests
{
    [Fact]
    public void Reads_a_recorded_track()
    {
        var gpx = Gpx.Read("""
            <?xml version="1.0"?>
            <gpx version="1.1" creator="horloge" xmlns="http://www.topografix.com/GPX/1/1">
              <metadata><name>Bestand</name></metadata>
              <trk><name>Ochtendloop</name><trkseg>
                <trkpt lat="52.0107" lon="4.29675"><time>2026-12-20T09:00:00Z</time></trkpt>
                <trkpt lat="52.0117" lon="4.29675"><ele>3.5</ele><time>2026-12-20T10:00:30+01:00</time></trkpt>
              </trkseg><trkseg>
                <trkpt lat="52.0127" lon="4.29675"><time>2026-12-20T09:02:00Z</time></trkpt>
              </trkseg></trk>
            </gpx>
            """);

        Assert.Equal("Ochtendloop", gpx.Name);
        Assert.True(gpx.Track.HasTime);
        Assert.True(gpx.Track.HasElevation);
        Assert.Equal(TimeSpan.FromMinutes(2), gpx.Track.Elapsed);
        Assert.Equal([false, false, true], gpx.Track.Points.Select(p => p.StartsSegment));
    }

    [Fact]
    public void Reads_a_planned_route_in_gpx_1_0()
    {
        var gpx = Gpx.Read("""
            <gpx version="1.0" xmlns="http://www.topografix.com/GPX/1/0"><name>Rondje</name>
              <rte><rtept lat="52.0" lon="4.3"/><rtept lat="onzin" lon="4.3"/><rtept lat="52.1" lon="4.3"/></rte>
            </gpx>
            """);

        Assert.Equal("Rondje", gpx.Name);
        Assert.False(gpx.Track.HasTime);
        Assert.Equal(11_119, gpx.Track.DistanceMeters, 5.0);
    }

    [Fact]
    public void Written_file_reads_back_the_same()
    {
        var points = TestTracks.Straight(100, 300);
        points[5] = points[5] with { StartsSegment = true, Elevation = 2.5 };

        var gpx = Gpx.Read(Gpx.Write("Rondje <Den Hoorn> & terug\u0001", new Track(points)));

        Assert.Equal("Rondje <Den Hoorn> & terug", gpx.Name);
        Assert.Equal(points.Count, gpx.Track.Points.Count);
        Assert.True(gpx.Track.Points[5].StartsSegment);
        Assert.Equal(2.5, gpx.Track.Points[5].Elevation);
        Assert.Equal(points[^1].Time, gpx.Track.Points[^1].Time);
    }

    [Theory]
    [InlineData("")]
    [InlineData("geen xml")]
    [InlineData("<html></html>")]
    [InlineData("<gpx></gpx>")]
    [InlineData("<!DOCTYPE gpx [<!ENTITY x SYSTEM \"file:///etc/passwd\">]><gpx>&x;</gpx>")]
    public void Unusable_files_give_a_clear_error(string xml) =>
        Assert.Throws<ImportException>(() => Gpx.Read(xml));
}
