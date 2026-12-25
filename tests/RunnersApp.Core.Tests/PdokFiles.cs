using System.Buffers.Binary;
using System.Globalization;
using System.IO.Compression;
using System.Text;

namespace RunnersApp.Core.Tests;

/// <summary>Antwoorden zoals PDOK ze geeft, voor een verzonnen stratenplan van evenwijdige straten.</summary>
public static class PdokFiles
{
    public const double South = 52.000;
    public const double West = 4.290;
    public const double Step = 0.002;
    public const int Streets = 10;

    /// <summary>Straten op elke <see cref="Step"/> graden, met een kruising op elk snijpunt.</summary>
    public static string Paths(string? next = null)
    {
        var features = new List<string>();
        for (var row = 0; row < Streets; row++)
        {
            for (var column = 0; column < Streets; column++)
            {
                if (column + 1 < Streets)
                {
                    features.Add(Path($"o{row}-{column}", (row, column), (row, column + 1)));
                }

                if (row + 1 < Streets)
                {
                    features.Add(Path($"n{row}-{column}", (row, column), (row + 1, column)));
                }
            }
        }

        return Collection(features, next);
    }

    public static string Collection(IEnumerable<string> features, string? next = null)
    {
        var link = next is null ? "" : $$"""{"rel":"next","href":"{{next}}"}""";
        return $$"""{"type":"FeatureCollection","features":[{{string.Join(',', features)}}],"links":[{{link}}]}""";
    }

    public static string Path(string id, (double Row, double Column) from, (double Row, double Column) to, string type = "straat", string use = "gemengd verkeer", string surface = "verhard") =>
        string.Create(
            CultureInfo.InvariantCulture,
            $$$"""{"type":"Feature","properties":{"lokaal_id":"{{{id}}}","typeweg":"{{{type}}}","hoofdverkeersgebruik":"{{{use}}}","verhardingstype":"{{{surface}}}","status":"in gebruik"},"geometry":{"type":"LineString","coordinates":[[{{{West + (from.Column * Step)}}},{{{South + (from.Row * Step)}}}],[{{{West + (to.Column * Step)}}},{{{South + (to.Row * Step)}}}]]}}""");

    public static string Place(string name, double latitude, double longitude) => string.Create(
        CultureInfo.InvariantCulture,
        $$$"""{"response":{"numFound":1,"docs":[{"type":"weg","weergavenaam":"{{{name}}}","centroide_ll":"POINT({{{longitude}}} {{{latitude}}})"}]}}""");

    /// <summary>Een hoogtebestand in dezelfde vorm als PDOK: float32, deflate per strook, floating point predictor.</summary>
    /// <param name="width">Aantal kolommen.</param>
    /// <param name="rows">Aantal rijen.</param>
    /// <param name="west">Lengtegraad van de linkerrand.</param>
    /// <param name="north">Breedtegraad van de bovenrand.</param>
    /// <param name="cell">Maat van een vakje in graden.</param>
    /// <param name="height">Hoogte per kolom en rij, of <c>null</c> waar niets gemeten is.</param>
    public static byte[] Heights(int width, int rows, double west, double north, double cell, Func<int, int, float?> height)
    {
        const int rowsPerStrip = 3;
        var strips = new List<byte[]>();
        for (var start = 0; start < rows; start += rowsPerStrip)
        {
            using var packed = new MemoryStream();
            using (var zlib = new ZLibStream(packed, CompressionLevel.Optimal, leaveOpen: true))
            {
                for (var row = start; row < Math.Min(rows, start + rowsPerStrip); row++)
                {
                    zlib.Write(PackRow(width, column => height(column, row)));
                }
            }

            strips.Add(packed.ToArray());
        }

        // Eerst de gegevens achter elkaar, daarna de lijst met kenmerken die ernaar verwijst.
        using var file = new MemoryStream();
        file.Write("II*\0\0\0\0\0"u8);
        var offsets = strips.Select(Append).ToArray();
        var entries = new List<byte>();
        AddShort(256, width);
        AddShort(257, rows);
        AddShort(258, 32);
        AddShort(259, 8);
        Add(273, 4, offsets.Length, [.. offsets.SelectMany(BitConverter.GetBytes)]);
        AddShort(278, rowsPerStrip);
        Add(279, 4, strips.Count, [.. strips.SelectMany(s => BitConverter.GetBytes((uint)s.Length))]);
        AddShort(317, 3);
        AddShort(339, 3);
        Add(33550, 12, 3, [.. new[] { cell, cell, 0 }.SelectMany(BitConverter.GetBytes)]);
        Add(33922, 12, 6, [.. new[] { 0, 0, 0, west, north, 0 }.SelectMany(BitConverter.GetBytes)]);

        var directory = Append([.. BitConverter.GetBytes((ushort)(entries.Count / 12)), .. entries, 0, 0, 0, 0]);
        var result = file.ToArray();
        BinaryPrimitives.WriteUInt32LittleEndian(result.AsSpan(4), directory);
        return result;

        void AddShort(ushort tag, int value) => Add(tag, 3, 1, BitConverter.GetBytes((ushort)value));

        void Add(ushort tag, ushort type, int count, byte[] data)
        {
            entries.AddRange(BitConverter.GetBytes(tag));
            entries.AddRange(BitConverter.GetBytes(type));
            entries.AddRange(BitConverter.GetBytes((uint)count));
            entries.AddRange(data.Length <= 4 ? [.. data, .. new byte[4 - data.Length]] : BitConverter.GetBytes(Append(data)));
        }

        uint Append(byte[] data)
        {
            var offset = (uint)file.Length;
            file.Write(data);
            return offset;
        }
    }

    public static byte[] Bytes(string text) => Encoding.UTF8.GetBytes(text);

    private static byte[] PackRow(int width, Func<int, float?> height)
    {
        var bytes = new byte[width * 4];
        for (var column = 0; column < width; column++)
        {
            var bits = BitConverter.SingleToUInt32Bits(height(column) ?? float.MaxValue);
            for (var plane = 0; plane < 4; plane++)
            {
                bytes[(plane * width) + column] = (byte)(bits >> (24 - (8 * plane)));
            }
        }

        for (var i = bytes.Length - 1; i > 0; i--)
        {
            bytes[i] -= bytes[i - 1];
        }

        return bytes;
    }
}
