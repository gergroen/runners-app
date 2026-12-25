using System.Globalization;
using System.Xml;
using System.Xml.Linq;

namespace RunnersApp.Core.Tracks;

public sealed record GpxDocument(string? Name, Track Track);

public sealed class GpxException : Exception
{
    public GpxException()
    {
    }

    public GpxException(string message)
        : base(message)
    {
    }

    public GpxException(string message, Exception innerException)
        : base(message, innerException)
    {
    }
}

/// <summary>Leest en schrijft GPX, het bestandsformaat dat afstandmeten.nl, RunnerMaps en sporthorloges delen.</summary>
public static class Gpx
{
    private static readonly XNamespace Namespace = "http://www.topografix.com/GPX/1/1";

    /// <exception cref="GpxException">Het bestand is geen bruikbare GPX; de melding is voor de gebruiker.</exception>
    public static GpxDocument Read(string xml)
    {
        XElement root;
        try
        {
            // Geen DTD's of externe verwijzingen: het bestand komt van buiten.
            var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null };
            using var reader = XmlReader.Create(new StringReader(xml.TrimStart('\uFEFF', ' ', '\r', '\n', '\t')), settings);
            root = XDocument.Load(reader).Root!;
        }
        catch (XmlException e)
        {
            throw new GpxException("Dit is geen geldig GPX-bestand.", e);
        }

        if (root.Name.LocalName != "gpx")
        {
            throw new GpxException("Dit is geen GPX-bestand.");
        }

        // Liever het gelopen spoor (trk); een geplande route (rte) alleen als dat ontbreekt.
        var points = Elements(root, "trk").SelectMany(t => Elements(t, "trkseg")).SelectMany(s => ReadPoints(s, "trkpt")).ToList();
        if (points.Count == 0)
        {
            points = [.. Elements(root, "rte").SelectMany(r => ReadPoints(r, "rtept"))];
        }

        if (points.Count < 2)
        {
            throw new GpxException("In dit GPX-bestand staat geen route of spoor.");
        }

        points[0] = points[0] with { StartsSegment = false };
        var name = Text(Elements(root, "trk").FirstOrDefault(), "name")
            ?? Text(Elements(root, "rte").FirstOrDefault(), "name")
            ?? Text(Elements(root, "metadata").FirstOrDefault(), "name")
            ?? Text(root, "name");
        return new GpxDocument(name, new Track(FillElevation(points)));
    }

    public static string Write(string name, Track track)
    {
        var segments = new List<XElement>();
        foreach (var point in track.Points)
        {
            if (segments.Count == 0 || point.StartsSegment)
            {
                segments.Add(new XElement(Namespace + "trkseg"));
            }

            segments[^1].Add(new XElement(
                Namespace + "trkpt",
                new XAttribute("lat", Number(point.Latitude, "0.######")),
                new XAttribute("lon", Number(point.Longitude, "0.######")),
                point.Elevation is { } elevation ? new XElement(Namespace + "ele", Number(elevation, "0.#")) : null,
                point.Time is { } time
                    ? new XElement(Namespace + "time", time.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.FFF'Z'", CultureInfo.InvariantCulture))
                    : null));
        }

        var document = new XElement(
            Namespace + "gpx",
            new XAttribute("version", "1.1"),
            new XAttribute("creator", "Runners App"),
            new XElement(Namespace + "metadata", new XElement(Namespace + "name", Clean(name))),
            new XElement(Namespace + "trk", new XElement(Namespace + "name", Clean(name)), segments));
        return "<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n" + document;
    }

    private static IEnumerable<TrackPoint> ReadPoints(XElement parent, string elementName)
    {
        var startsSegment = true;
        foreach (var element in Elements(parent, elementName))
        {
            if (!TryNumber(element.Attribute("lat")?.Value, out var latitude)
                || !TryNumber(element.Attribute("lon")?.Value, out var longitude)
                || !Geo.IsValid(latitude, longitude))
            {
                continue;
            }

            DateTimeOffset? time = DateTimeOffset.TryParse(
                Text(element, "time"),
                CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal,
                out var parsed) ? parsed : null;
            double? elevation = TryNumber(Text(element, "ele"), out var meters) ? meters : null;
            yield return new TrackPoint(latitude, longitude, elevation, time, startsSegment);
            startsSegment = false;
        }
    }

    // Horloges slaan soms een hoogte over; de vorige waarde is dan de beste schatting.
    private static List<TrackPoint> FillElevation(List<TrackPoint> points)
    {
        var last = points.Find(p => p.Elevation is not null).Elevation;
        if (last is null)
        {
            return points;
        }

        for (var i = 0; i < points.Count; i++)
        {
            last = points[i].Elevation ?? last;
            points[i] = points[i] with { Elevation = last };
        }

        return points;
    }

    // GPX 1.0 en 1.1 verschillen alleen in namespace; vergelijk daarom op naam.
    private static IEnumerable<XElement> Elements(XElement? parent, string name) =>
        parent?.Elements().Where(e => e.Name.LocalName == name) ?? [];

    private static string? Text(XElement? parent, string name) =>
        Elements(parent, name).FirstOrDefault()?.Value.Trim() is { Length: > 0 } text ? text : null;

    private static bool TryNumber(string? text, out double value) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value) && double.IsFinite(value);

    private static string Number(double value, string format) => value.ToString(format, CultureInfo.InvariantCulture);

    private static string Clean(string text) => string.Concat(text.Where(XmlConvert.IsXmlChar));
}
