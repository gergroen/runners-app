using System.Buffers.Text;
using System.IO.Compression;
using System.Text;
using System.Xml.Linq;
using RunnersApp.Core.Activities;
using RunnersApp.Core.Sharing;
using RunnersApp.Core.Tracks;

namespace RunnersApp.Core.Tests;

public class SharingTests
{
    private static readonly Track LongRun = new(Enumerable.Range(0, 10_000).Select(i => new TrackPoint(
        52 + (Math.Sin(i / 90d) * 0.02) + (i * 0.00001),
        4.3 + (Math.Cos(i / 70d) * 0.03),
        i % 7,
        TestTracks.Start.AddSeconds(i))));

    private static Activity Activity => ActivityFactory.FromTrack(
        LongRun, "Rondje <b>plas</b>", ActivityType.LongRun, ActivitySource.Gpx, TimeZoneInfo.Utc) with
    { Notes = "geheime notitie" };

    [Fact]
    public void Link_round_trips_and_stays_short_enough_to_send()
    {
        var card = ShareCard.ForActivity(Activity, LongRun);
        var text = ShareCodec.Encode(card);

        Assert.True(text.Length < 2_000, $"Link is {text.Length} tekens.");
        Assert.True(ShareCodec.TryDecode(text, out var decoded));
        Assert.Equal(card.ToText(), decoded.ToText());
        Assert.Equal(card.Route, decoded.Route);
    }

    [Fact]
    public void Shared_route_hides_start_and_finish_and_all_times()
    {
        var route = TrackCodec.Decode(ShareCard.ForActivity(Activity, LongRun).Route!);

        Assert.All(route.Points, p => Assert.True(Geo.Distance(LongRun.Points[0], p) > ShareCard.HiddenRadiusMeters - 2));
        Assert.All(route.Points, p => Assert.True(Geo.Distance(LongRun.Points[^1], p) > ShareCard.HiddenRadiusMeters - 2));
        Assert.False(route.HasTime);
    }

    [Fact]
    public void Nothing_private_leaks_without_asking()
    {
        var card = ShareCard.ForActivity(Activity, route: null);

        Assert.Null(card.Route);
        Assert.DoesNotContain("geheime", card.ToText(), StringComparison.Ordinal);
    }

    [Fact]
    public void Too_short_route_is_left_out_entirely() =>
        Assert.Null(ShareCard.ForActivity(Activity, new Track(TestTracks.Straight(300, 300))).Route);

    [Fact]
    public void Image_is_well_formed_and_escapes_titles()
    {
        var svg = XElement.Parse(ShareImage.Render(ShareCard.ForActivity(Activity, LongRun)));

        Assert.Contains(svg.Elements(), e => e.Value == "Rondje <b>plas</b>");
        Assert.Contains(svg.Elements(), e => e.Name.LocalName == "path");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("geen-geldige-link")]
    [InlineData("%%%")]
    public void Broken_links_are_refused(string? text) => Assert.False(ShareCodec.TryDecode(text, out _));

    [Theory]
    [InlineData("{}")]
    [InlineData("null")]
    [InlineData("""{"kind":"a","title":null}""")]
    [InlineData("""{"kind":"a","title":"b","facts":[null]}""")]
    [InlineData("""{"kind":"a","title":"b","route":"kapot"}""")]
    public void Crafted_links_are_refused(string json) => Assert.False(ShareCodec.TryDecode(Pack(json), out _));

    [Fact]
    public void Zip_bomb_is_refused() =>
        Assert.False(ShareCodec.TryDecode(Pack($$"""{"kind":"a","title":"{{new string('x', 5_000_000)}}"}"""), out _));

    private static string Pack(string json)
    {
        using var output = new MemoryStream();
        using (var deflate = new DeflateStream(output, CompressionLevel.Optimal))
        {
            deflate.Write(Encoding.UTF8.GetBytes(json));
        }

        return Base64Url.EncodeToString(output.ToArray());
    }
}
