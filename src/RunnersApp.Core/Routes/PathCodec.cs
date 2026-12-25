using System.Globalization;
using System.Text;
using RunnersApp.Core.Tracks;

namespace RunnersApp.Core.Routes;

/// <summary>Compacte tekstvorm van paden om op het apparaat te bewaren, ongeveer een tiende van wat PDOK stuurt.</summary>
public static class PathCodec
{
    /// <summary>Verandert de vorm, verhoog dan dit getal: wat er al staat, telt dan als niet bewaard.</summary>
    private const string Version = "paden 1";

    public static string Encode(IReadOnlyList<PathSegment> segments)
    {
        var text = new StringBuilder(Version);
        foreach (var segment in segments)
        {
            text.Append(CultureInfo.InvariantCulture, $"\n{(int)segment.Kind}\t{segment.Id}\t{TrackCodec.Encode(new Track(segment.Points))}");
        }

        return text.ToString();
    }

    /// <returns>De paden, of <c>null</c> als de tekst van een andere versie is.</returns>
    /// <exception cref="FormatException">De tekst is beschadigd.</exception>
    public static IReadOnlyList<PathSegment>? Decode(string text)
    {
        var lines = text.Split('\n');
        return lines[0] == Version ? [.. lines.Skip(1).Select(ReadLine)] : null;
    }

    private static PathSegment ReadLine(string line) =>
        line.Split('\t') is [var kind, var id, var points] && int.TryParse(kind, NumberStyles.None, CultureInfo.InvariantCulture, out var number) && Enum.IsDefined((PathKind)number)
            ? new PathSegment(id, (PathKind)number, TrackCodec.Decode(points).Points)
            : throw new FormatException("Ongeldig pad.");
}
