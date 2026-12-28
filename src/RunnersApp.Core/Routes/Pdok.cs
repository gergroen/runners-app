using System.Globalization;
using System.Text.Json;
using RunnersApp.Core.Tracks;

namespace RunnersApp.Core.Routes;

public sealed record Place(string Name, TrackPoint Position, bool IsExact);

/// <summary>
/// Adressen en antwoorden van PDOK, de open kaartgegevens van de overheid: paden uit TOP10NL,
/// plaatsen en adressen uit de Locatieserver en hoogtes uit het AHN. Alleen Nederland.
/// </summary>
public static class Pdok
{
    private const string Paths = "https://api.pdok.nl/kadaster/brt-top10nl/ogc/v1/collections/wegdeel_hartlijn/items";
    private const string Places = "https://api.pdok.nl/bzk/locatieserver/search/v3_1/free";
    private const string Nearest = "https://api.pdok.nl/bzk/locatieserver/search/v3_1/reverse";
    private const string Heights = "https://service.pdok.nl/rws/ahn/wcs/v1_0";
    private const string Degrees = "http://www.opengis.net/def/crs/EPSG/0/4326";
    private const double MetersPerDegree = 111_195;

    // Hier mag of wil je niet lopen.
    private static readonly HashSet<string> Forbidden =
        ["autosnelweg", "veerverbinding", "startbaan, landingsbaan", "rolbaan, platform", "snelverkeer", "vliegverkeer", "busverkeer"];

    // Hierbij wil je dichtbij beginnen; bij een woonplaats of gemeente eerst het overzicht.
    private static readonly HashSet<string> ExactTypes = ["adres", "weg", "postcode", "perceel", "hectometerpaal"];

    /// <summary>De grijze kaart: op de gekleurde valt een oranje route weg op de gele en oranje wegen.</summary>
    public static string MapUrl(MapTile tile, bool aerial) => aerial
        ? $"https://service.pdok.nl/hwh/luchtfotorgb/wmts/v1_0/Actueel_orthoHR/{Place(tile)}.jpeg"
        : $"https://service.pdok.nl/brt/achtergrondkaart/wmts/v2_0/grijs/{Place(tile)}.png";

    /// <summary>De gekleurde kaart, die nog bij omgevingen staat die met een oudere app bewaard zijn.</summary>
    public static string ColorMapUrl(MapTile tile) => $"https://service.pdok.nl/brt/achtergrondkaart/wmts/v2_0/standaard/{Place(tile)}.png";

    private static string Place(MapTile tile) => string.Create(CultureInfo.InvariantCulture, $"EPSG:3857/{tile.Zoom}/{tile.X}/{tile.Y}");

    /// <summary>Buiten Nederland heeft PDOK geen kaart; daar hoeft de app ook niets op te vragen.</summary>
    public static bool Covers(MapTile tile)
    {
        var perPixel = Math.Pow(2, -tile.Zoom) * WebMercator.TileSize;
        var northWest = WebMercator.ToPoint(tile.X * perPixel, tile.Y * perPixel);
        var southEast = WebMercator.ToPoint((tile.X + 1) * perPixel, (tile.Y + 1) * perPixel);
        return northWest.Latitude > 50.7 && southEast.Latitude < 53.7 && southEast.Longitude > 3.2 && northWest.Longitude < 7.3;
    }

    public static string PathsUrl(PathTile tile)
    {
        var (west, south, east, north) = tile.Bounds;
        return string.Create(CultureInfo.InvariantCulture, $"{Paths}?f=json&limit=1000&bbox={west:0.######},{south:0.######},{east:0.######},{north:0.######}");
    }

    public static string PlacesUrl(string text) =>
        $"{Places}?rows=6&fl=weergavenaam,centroide_ll,type&q={Uri.EscapeDataString(text)}";

    /// <summary>De woonplaats bij een plek.</summary>
    public static string TownUrl(TrackPoint point) => string.Create(
        CultureInfo.InvariantCulture,
        $"{Nearest}?type=woonplaats&rows=1&fl=weergavenaam,centroide_ll,type&lat={point.Latitude:0.###}&lon={point.Longitude:0.###}");

    /// <summary>De straat bij een plek, zoals het begin van een route.</summary>
    public static string StreetUrl(TrackPoint point) => string.Create(
        CultureInfo.InvariantCulture,
        $"{Nearest}?type=weg&rows=1&fl=weergavenaam,centroide_ll,type&lat={point.Latitude:0.####}&lon={point.Longitude:0.####}");

    /// <summary>Hoogtes rond een route, met een meetpunt per 5 meter of minder als het gebied groot is.</summary>
    public static string HeightsUrl(Track track)
    {
        const double margin = 0.0005;
        const double metersPerCell = 5;
        const int maxCells = 500;
        var (south, north) = (track.Points.Min(p => p.Latitude) - margin, track.Points.Max(p => p.Latitude) + margin);
        var (west, east) = (track.Points.Min(p => p.Longitude) - margin, track.Points.Max(p => p.Longitude) + margin);
        var width = (east - west) * MetersPerDegree * Math.Cos(double.DegreesToRadians(south));
        return string.Create(
            CultureInfo.InvariantCulture,
            $"{Heights}?SERVICE=WCS&VERSION=2.0.1&REQUEST=GetCoverage&COVERAGEID=dtm_05m&FORMAT=image/tiff&INTERPOLATION=AVERAGE&SUBSETTINGCRS={Degrees}&OUTPUTCRS={Degrees}&SUBSET=x({west:0.######},{east:0.######})&SUBSET=y({south:0.######},{north:0.######})&SCALESIZE=x({Cells(width)}),y({Cells((north - south) * MetersPerDegree)})");

        static int Cells(double meters) => Math.Clamp((int)(meters / metersPerCell), 8, maxCells);
    }

    /// <returns>De paden, en het adres van de volgende bladzijde als het er veel zijn.</returns>
    /// <exception cref="MapServiceException">Het antwoord is onbruikbaar.</exception>
    public static (IReadOnlyList<PathSegment> Segments, string? Next) ReadPaths(ReadOnlyMemory<byte> json) => Read(json, root =>
    {
        var segments = new List<PathSegment>();
        foreach (var feature in root.GetProperty("features").EnumerateArray())
        {
            var properties = feature.GetProperty("properties");
            var (type, use) = (Text(properties, "typeweg"), Text(properties, "hoofdverkeersgebruik"));
            if (Forbidden.Contains(type) || Forbidden.Contains(use) || Text(properties, "status") is not ("in gebruik" or ""))
            {
                continue;
            }

            var kind = Kind(type, use, Text(properties, "verhardingstype"));
            var geometry = feature.GetProperty("geometry");
            var coordinates = geometry.GetProperty("coordinates");
            var id = Text(properties, "lokaal_id");
            if (Text(geometry, "type") == "LineString")
            {
                segments.Add(new PathSegment(id, kind, Line(coordinates)));
            }
            else
            {
                segments.AddRange(coordinates.EnumerateArray().Select((line, i) => new PathSegment($"{id}/{i}", kind, Line(line))));
            }
        }

        // Alleen verder bij dezelfde bron, wat er ook in het antwoord staat.
        var next = root.TryGetProperty("links", out var links)
            ? links.EnumerateArray().Where(l => Text(l, "rel") == "next").Select(l => Text(l, "href")).FirstOrDefault()
            : null;
        return ((IReadOnlyList<PathSegment>)segments, next?.StartsWith(Paths + "?", StringComparison.Ordinal) == true ? next : null);
    });

    /// <exception cref="MapServiceException">Het antwoord is onbruikbaar.</exception>
    public static IReadOnlyList<Place> ReadPlaces(ReadOnlyMemory<byte> json) => Read(json, root =>
    {
        var places = new List<Place>();
        foreach (var item in root.GetProperty("response").GetProperty("docs").EnumerateArray())
        {
            // Bijvoorbeeld POINT(4.27964179 52.01906197): eerst de lengtegraad.
            var parts = Text(item, "centroide_ll").Replace("POINT(", "", StringComparison.Ordinal).TrimEnd(')').Split(' ');
            if (parts.Length == 2
                && double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var longitude)
                && double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var latitude)
                && Geo.IsValid(latitude, longitude))
            {
                places.Add(new Place(Text(item, "weergavenaam"), new TrackPoint(latitude, longitude), ExactTypes.Contains(Text(item, "type"))));
            }
        }

        // Dezelfde naam komt vaker voor, bijvoorbeeld als straat en als postcodegebied.
        return (IReadOnlyList<Place>)[.. places.DistinctBy(p => p.Name)];
    });

    private static PathKind Kind(string type, string use, string surface) => (type, use) switch
    {
        ("hoofdweg" or "regionale weg", _) => PathKind.MainRoad,
        (_, "voetgangers") => PathKind.Footpath,
        (_, "fietsers, bromfietsers" or "ruiters") => PathKind.Cyclepath,
        ("overig", _) when surface != "verhard" => PathKind.Cyclepath,
        _ => PathKind.Street,
    };

    private static T Read<T>(ReadOnlyMemory<byte> json, Func<JsonElement, T> read)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            return read(document.RootElement);
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or KeyNotFoundException or FormatException or IndexOutOfRangeException)
        {
            throw new MapServiceException("PDOK gaf een onverwacht antwoord.", e);
        }
    }

    private static string Text(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString()! : "";

    // Even precies als PathCodec, anders sluiten opgehaalde en bewaarde stukken niet op elkaar aan.
    private static TrackPoint[] Line(JsonElement coordinates) =>
        [.. coordinates.EnumerateArray().Select(c => new TrackPoint(Math.Round(c[1].GetDouble(), 6), Math.Round(c[0].GetDouble(), 6)))];
}
