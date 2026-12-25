using System.Globalization;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using RunnersApp.Core.Tracks;

namespace RunnersApp.Core.Sharing;

/// <summary>Tekent een kaartje als vierkante SVG; de browser maakt er een PNG van om te delen.</summary>
public static class ShareImage
{
    public const int Size = 1080;
    private const int Margin = 80;
    private static readonly XNamespace Svg = "http://www.w3.org/2000/svg";

    public static string Render(ShareCard card)
    {
        var svg = new XElement(
            Svg + "svg",
            new XAttribute("width", Size),
            new XAttribute("height", Size),
            new XAttribute("viewBox", $"0 0 {Size} {Size}"),
            new XAttribute("font-family", "system-ui, -apple-system, 'Segoe UI', Roboto, sans-serif"),
            new XElement(Svg + "rect", new XAttribute("width", Size), new XAttribute("height", Size), new XAttribute("fill", "#0e3d7e")),
            Text(card.Kind.ToUpperInvariant(), Margin, 130, 32, "#b6d5f8", 600),
            Text(Shorten(card.Title, 24), Margin, 225, 76, "#ffffff", 700),
            card.Subtitle is null ? null : Text(Shorten(card.Subtitle, 44), Margin, 285, 36, "#cce3fd", 400));

        var route = card.Route is null ? null : TrackCodec.Decode(card.Route);
        if (route is { Points.Count: > 1 })
        {
            var view = MapView.Fit(route, Size - (2 * Margin), 420);
            var scale = Math.Min((Size - (2 * Margin)) / view.Width, 420 / view.Height);
            svg.Add(new XElement(
                Svg + "path",
                new XAttribute("d", Path(view, scale)),
                new XAttribute("transform", $"translate({Margin} 330)"),
                new XAttribute("fill", "none"),
                new XAttribute("stroke", "#f47230"),
                new XAttribute("stroke-width", 10),
                new XAttribute("stroke-linejoin", "round"),
                new XAttribute("stroke-linecap", "round")));
        }

        // Met route onderin in twee kolommen, zonder route groot onder elkaar.
        var facts = card.Facts.Take(4).ToList();
        for (var i = 0; i < facts.Count; i++)
        {
            var (x, y, size) = route is null
                ? (Margin, 430 + (i * 145), 84)
                : (Margin + (i % 2 * 480), 850 + (i / 2 * 120), 56);
            svg.Add(Text(facts[i].Label, x, y - size, 28, "#b6d5f8", 400));
            svg.Add(Text(Shorten(facts[i].Value, 20), x, y, size, "#ffffff", 700));
        }

        svg.Add(Text("Runners App", Size - Margin, 130, 28, "#b6d5f8", 400, "end"));
        return svg.ToString(SaveOptions.DisableFormatting);
    }

    public static string Path(MapView view, double scale = 1)
    {
        var path = new StringBuilder();
        for (var i = 0; i < view.Points.Count; i++)
        {
            var ((x, y), startsSegment) = view.Points[i];
            path.Append(i == 0 || startsSegment ? 'M' : 'L')
                .Append((x * scale).ToString("0.#", CultureInfo.InvariantCulture))
                .Append(' ')
                .Append((y * scale).ToString("0.#", CultureInfo.InvariantCulture));
        }

        return path.ToString();
    }

    private static XElement Text(string text, int x, int y, int size, string color, int weight, string anchor = "start") =>
        new(
            Svg + "text",
            new XAttribute("x", x),
            new XAttribute("y", y),
            new XAttribute("font-size", size),
            new XAttribute("font-weight", weight),
            new XAttribute("fill", color),
            new XAttribute("text-anchor", anchor),
            string.Concat(text.Where(XmlConvert.IsXmlChar)));

    private static string Shorten(string text, int length) => text.Length <= length ? text : text[..(length - 1)].TrimEnd() + "…";
}
