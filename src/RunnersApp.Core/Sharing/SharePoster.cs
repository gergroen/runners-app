using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using RunnersApp.Core.Tracks;

namespace RunnersApp.Core.Sharing;

/// <param name="Tile">Waar het stukje kaart hoort.</param>
/// <param name="DataUrl">Het plaatje zelf: een afbeelding om te delen kan niets van internet halen.</param>
public sealed record MapPicture(MapTile Tile, string DataUrl);

/// <summary>Tekent een geplande loop als staande SVG, met de route op de kaart en alles wat een loper wil weten.</summary>
public static partial class SharePoster
{
    public const int Width = 1080;
    public const int Height = 1350;

    private const int Margin = 80;
    private const int Inner = Width - (2 * Margin);
    private const int MapTop = 325;
    private const int MapHeight = 340;
    private const int FactsBottom = Height - 85;
    private const int LabelWidth = 205;
    private const string Pale = "#b6d5f8";

    /// <summary>Het stuk kaart achter de route.</summary>
    public static MapView MapOf(Track route) => MapView.Fit(route, Inner, MapHeight, padding: 40);

    internal static XElement Draw(ShareCard card, IReadOnlyList<MapPicture> map)
    {
        var ns = ShareImage.Svg;
        var svg = new XElement(
            ns + "svg",
            new XAttribute("width", Width),
            new XAttribute("height", Height),
            new XAttribute("viewBox", $"0 0 {Width} {Height}"),
            new XAttribute("font-family", ShareImage.Font),
            new XElement(ns + "rect", new XAttribute("width", Width), new XAttribute("height", Height), new XAttribute("fill", ShareImage.Background)),
            ShareImage.Text(card.Kind.ToUpperInvariant(), Margin, 96, 32, Pale, 600),
            ShareImage.Text("Runners App", Width - Margin, 96, 28, Pale, 400, "end"),
            DrawTitle(card.Title),
            ShareImage.Text(Fit(card.Subtitle ?? "", Inner, 50), Margin, 280, 50, "#ffb48a", 700));

        var route = card.Route is null ? null : TrackCodec.Decode(card.Route);
        var hasMap = route is { Points.Count: > 1 };
        if (hasMap)
        {
            svg.Add(DrawMap(MapOf(route!), map));
        }

        DrawFacts(svg, card.Facts, hasMap ? MapTop + MapHeight + 30 : MapTop + 30);
        string?[] sources =
        [
            card.Facts.Any(f => f.Label == ShareCard.WeatherLabel) ? "Weer: Open-Meteo.com" : null,
            hasMap && map.Count > 0 ? "Kaart: © Kadaster / PDOK" : null,
        ];
        if (string.Join(" · ", sources.Where(s => s is not null)) is { Length: > 0 } credit)
        {
            svg.Add(ShareImage.Text($"{credit} (CC BY 4.0)", Margin, Height - 40, 22, Pale, 400));
        }

        return svg;
    }

    /// <summary>Een lange naam komt kleiner, en als het moet op twee regels.</summary>
    private static IEnumerable<XElement> DrawTitle(string title)
    {
        foreach (var size in (int[])[76, 54])
        {
            if (TextWidth(title, size) <= Inner)
            {
                return [ShareImage.Text(title, Margin, 200, size, "#ffffff", 700)];
            }
        }

        const int small = 46;
        var lines = Wrap(title, Inner, small);
        return lines.Count == 1
            ? [ShareImage.Text(lines[0], Margin, 200, small, "#ffffff", 700)]
            : [
                ShareImage.Text(lines[0], Margin, 165, small, "#ffffff", 700),
                ShareImage.Text(Fit(string.Join(' ', lines.Skip(1)), Inner, small), Margin, 218, small, "#ffffff", 700),
            ];
    }

    private static XElement DrawMap(MapView view, IReadOnlyList<MapPicture> map)
    {
        var ns = ShareImage.Svg;
        var scale = Inner / view.Width;
        var path = ShareImage.Path(view);
        var (x, y) = view.Points[0].Position;
        return new XElement(
            ns + "g",
            new XElement(ns + "clipPath", new XAttribute("id", "kaart"), Panel()),
            new XElement(
                ns + "g",
                new XAttribute("clip-path", "url(#kaart)"),
                Panel(new XAttribute("fill", "#1a4f99")),
                new XElement(
                    ns + "g",
                    new XAttribute("transform", $"translate({Margin} {MapTop}) scale({N(scale)})"),

                    // Net iets te groot, anders zie je naden tussen de stukjes kaart.
                    map.Select(p => new XElement(
                        ns + "image",
                        new XAttribute("href", p.DataUrl),
                        new XAttribute("x", N(p.Tile.Left)),
                        new XAttribute("y", N(p.Tile.Top)),
                        new XAttribute("width", N(MapView.TileSize + 0.5)),
                        new XAttribute("height", N(MapView.TileSize + 0.5)))),
                    Line("#ffffff", 16),
                    Line("#f47230", 9),
                    new XElement(
                        ns + "circle",
                        new XAttribute("cx", N(x)),
                        new XAttribute("cy", N(y)),
                        new XAttribute("r", N(12 / scale)),
                        new XAttribute("fill", "#ffffff"),
                        new XAttribute("stroke", "#191919"),
                        new XAttribute("stroke-width", N(7 / scale))))));

        static XElement Panel(XAttribute? fill = null) => new(
            ShareImage.Svg + "rect",
            new XAttribute("x", Margin),
            new XAttribute("y", MapTop),
            new XAttribute("width", Inner),
            new XAttribute("height", MapHeight),
            new XAttribute("rx", 28),
            fill);

        XElement Line(string color, double width) => new(
            ns + "path",
            new XAttribute("d", path),
            new XAttribute("fill", "none"),
            new XAttribute("stroke", color),
            new XAttribute("stroke-width", N(width / scale)),
            new XAttribute("stroke-linejoin", "round"),
            new XAttribute("stroke-linecap", "round"));
    }

    /// <summary>Alle regels onder elkaar, zo groot als ze passen en verdeeld over de ruimte.</summary>
    private static void DrawFacts(XElement svg, IReadOnlyList<ShareFact> facts, int top)
    {
        const int valueWidth = Inner - LabelWidth;
        foreach (var size in (int[])[46, 40, 36, 32, 28, 25])
        {
            var isSmallest = size == 25;
            var (line, gap) = (size * 1.28, size * 0.55);
            var values = facts.Select(f => Wrap(f.Value, valueWidth, size)).ToList();
            if (values.Sum(v => (v.Count * line) + gap) > FactsBottom - top)
            {
                if (!isSmallest)
                {
                    continue;
                }

                values = [.. values.Select(v => v.Count <= 2 ? v : [v[0], Fit($"{v[1]} {v[2]}", valueWidth, size)])];
            }

            // Blijft er ruimte over, dan komt die tussen de regels.
            var room = FactsBottom - top - (values.Sum(v => v.Count) * line);
            gap = Math.Clamp(room / Math.Max(1, facts.Count), gap, size);
            var y = top + (double)size;
            foreach (var (fact, value) in facts.Zip(values))
            {
                svg.Add(ShareImage.Text(fact.Label, Margin, (int)y, Math.Min(size, 32), Pale, 400));
                foreach (var text in value)
                {
                    svg.Add(ShareImage.Text(text, Margin + LabelWidth, (int)y, size, "#ffffff", 600));
                    y += line;
                }

                y += gap;
            }

            return;
        }
    }

    private static List<string> Wrap(string text, double width, int size)
    {
        List<string> lines = [];
        var line = "";
        foreach (var word in AfterNumber().Replace(text, "\u00a0").Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            var longer = line.Length == 0 ? word : $"{line} {word}";
            if (line.Length > 0 && TextWidth(longer, size) > width)
            {
                lines.Add(Fit(line, width, size));
                longer = word;
            }

            line = longer;
        }

        lines.Add(Fit(line, width, size));
        return lines;
    }

    private static string Fit(string text, double width, int size)
    {
        if (TextWidth(text, size) <= width)
        {
            return text;
        }

        var length = text.Length;
        while (length > 0 && TextWidth(text[..length], size) > width - size)
        {
            length--;
        }

        return text[..length].TrimEnd(' ', ',', '·') + "…";
    }

    /// <summary>
    /// Ongeveer hoe breed een tekst wordt, aan de ruime kant. Elk apparaat tekent met zijn eigen letter, en
    /// meten kan pas in de browser.
    /// </summary>
    private static double TextWidth(string text, int size) => size * text.Sum(c => c switch
    {
        'i' or 'j' or 'l' or 'I' or '.' or ',' or ':' or ';' or '\'' or '|' or '!' or '·' => 0.3,
        'f' or 'r' or 't' or ' ' or '\u00a0' or '-' or '(' or ')' or '/' => 0.38,
        'm' or 'w' or 'M' or 'W' or '%' => 0.92,
        >= 'A' and <= 'Z' => 0.7,
        _ => 0.59,
    });

    /// <summary>Een getal en zijn eenheid blijven op dezelfde regel.</summary>
    [GeneratedRegex(@"(?<=\d) ")]
    private static partial Regex AfterNumber();

    private static string N(double value) => value.ToString("0.###", CultureInfo.InvariantCulture);
}
