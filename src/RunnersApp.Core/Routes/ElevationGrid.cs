using System.Buffers.Binary;
using System.IO.Compression;
using System.Runtime.InteropServices;
using RunnersApp.Core.Tracks;

namespace RunnersApp.Core.Routes;

/// <summary>
/// Een raster met hoogtes uit het AHN. Leest precies het soort GeoTIFF dat PDOK levert: een laag
/// kommagetallen, per strook ingepakt met deflate en de "floating point predictor".
/// </summary>
public sealed class ElevationGrid
{
    private const int MaxSize = 2_000;

    /// <summary>Op water en onder gebouwen is er geen meting; PDOK vult dan een onmogelijk groot getal in.</summary>
    private const float Highest = 9_000;

    private readonly int _width;
    private readonly int _height;
    private readonly float[] _values;
    private readonly double _west;
    private readonly double _north;
    private readonly double _cellWidth;
    private readonly double _cellHeight;

    private ElevationGrid(ReadOnlySpan<byte> file)
    {
        if (!file.StartsWith("II*\0"u8))
        {
            throw new FormatException("Geen TIFF-bestand.");
        }

        var tags = new Dictionary<int, double[]>();
        var directory = (int)BinaryPrimitives.ReadUInt32LittleEndian(file[4..]);
        for (var i = 0; i < BinaryPrimitives.ReadUInt16LittleEndian(file[directory..]); i++)
        {
            var entry = file.Slice(directory + 2 + (12 * i), 12);
            tags[BinaryPrimitives.ReadUInt16LittleEndian(entry)] = Values(file, entry);
        }

        (_width, _height) = ((int)tags[256][0], (int)tags[257][0]);
        if (_width is < 1 or > MaxSize || _height is < 1 or > MaxSize
            || tags[258] is not [32] || tags[259] is not [8] || tags[339] is not [3] || tags[317] is not [3])
        {
            throw new FormatException("Onbekend soort hoogtebestand.");
        }

        // Het hoekpunt linksboven en de maat van een vakje, in graden.
        (_cellWidth, _cellHeight) = (tags[33550][0], tags[33550][1]);
        (_west, _north) = (tags[33922][3], tags[33922][4]);

        _values = new float[_width * _height];
        var rowSize = _width * sizeof(float);
        var row = 0;
        foreach (var (offset, length) in tags[273].Zip(tags[279]))
        {
            using var strip = new ZLibStream(new MemoryStream(file.Slice((int)offset, (int)length).ToArray()), CompressionMode.Decompress);
            var bytes = new byte[rowSize];
            while (row < _height && strip.ReadAtLeast(bytes, rowSize, throwOnEndOfStream: false) == rowSize)
            {
                Unpack(bytes, _values.AsSpan(row * _width, _width));
                row++;
            }
        }

        if (row != _height)
        {
            throw new FormatException("Het hoogtebestand is niet compleet.");
        }
    }

    /// <exception cref="MapServiceException">Het bestand is onbruikbaar.</exception>
    public static ElevationGrid Read(ReadOnlySpan<byte> file)
    {
        try
        {
            return new ElevationGrid(file);
        }
        catch (Exception e) when (e is FormatException or ArgumentException or InvalidDataException or KeyNotFoundException or IndexOutOfRangeException or OverflowException)
        {
            throw new MapServiceException("PDOK gaf een onverwacht antwoord.", e);
        }
    }

    /// <summary>Geeft een route hoogtes. Op een brug of boven water geldt de lijn tussen de oevers.</summary>
    /// <returns>De route met een punt per 25 meter, of <c>null</c> als hier niets gemeten is.</returns>
    public Track? AddTo(Track track)
    {
        var points = TrackEditing.Densify(track, 25).Points;
        var known = points.Select((p, i) => (Index: i, Height: At(p))).Where(x => x.Height is not null).Select(x => (x.Index, Height: x.Height!.Value)).ToList();
        if (known.Count == 0)
        {
            return null;
        }

        var next = 0;
        return new Track(points.Select((point, i) =>
        {
            while (next < known.Count - 1 && known[next].Index < i)
            {
                next++;
            }

            var (after, before) = (known[next], known[Math.Max(0, next - 1)]);
            var height = after.Index <= i || before.Index >= i
                ? after.Height
                : double.Lerp(before.Height, after.Height, (double)(i - before.Index) / (after.Index - before.Index));
            return point with { Elevation = Math.Round(height, 1) };
        }).ToList());
    }

    /// <summary>De hoogte op een plek, gemiddeld over de vier vakjes eromheen.</summary>
    public double? At(TrackPoint point)
    {
        var x = ((point.Longitude - _west) / _cellWidth) - 0.5;
        var y = ((_north - point.Latitude) / _cellHeight) - 0.5;
        var (column, row) = ((int)Math.Floor(x), (int)Math.Floor(y));
        double sum = 0, weights = 0;
        for (var r = row; r <= row + 1; r++)
        {
            for (var c = column; c <= column + 1; c++)
            {
                if (r >= 0 && r < _height && c >= 0 && c < _width && _values[(r * _width) + c] is var value && Math.Abs(value) < Highest)
                {
                    var weight = (1 - Math.Abs(x - c)) * (1 - Math.Abs(y - r));
                    sum += value * weight;
                    weights += weight;
                }
            }
        }

        return weights > 0.01 ? sum / weights : null;
    }

    // Elke byte is bewaard als verschil met de vorige, met eerst alle hoogste bytes van de rij, dan de op een na hoogste, enzovoort.
    private static void Unpack(byte[] bytes, Span<float> row)
    {
        for (var i = 1; i < bytes.Length; i++)
        {
            bytes[i] += bytes[i - 1];
        }

        for (var i = 0; i < row.Length; i++)
        {
            row[i] = BitConverter.UInt32BitsToSingle(
                ((uint)bytes[i] << 24) | ((uint)bytes[row.Length + i] << 16) | ((uint)bytes[(2 * row.Length) + i] << 8) | bytes[(3 * row.Length) + i]);
        }
    }

    private static double[] Values(ReadOnlySpan<byte> file, ReadOnlySpan<byte> entry)
    {
        var size = BinaryPrimitives.ReadUInt16LittleEndian(entry[2..]) switch { 3 => 2, 4 => 4, 12 => 8, _ => 0 };
        var count = (int)BinaryPrimitives.ReadUInt32LittleEndian(entry[4..]);
        if (size == 0)
        {
            return [];
        }

        var data = size * count <= 4 ? entry[8..] : file[(int)BinaryPrimitives.ReadUInt32LittleEndian(entry[8..])..];
        data = data[..(size * count)];
        return size switch
        {
            2 => [.. MemoryMarshal.Cast<byte, ushort>(data).ToArray().Select(v => (double)v)],
            4 => [.. MemoryMarshal.Cast<byte, uint>(data).ToArray().Select(v => (double)v)],
            _ => MemoryMarshal.Cast<byte, double>(data).ToArray(),
        };
    }
}
