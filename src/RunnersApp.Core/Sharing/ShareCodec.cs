using System.Buffers.Text;
using System.Diagnostics.CodeAnalysis;
using System.IO.Compression;
using System.Text.Json;
using RunnersApp.Core.Storage;
using RunnersApp.Core.Tracks;

namespace RunnersApp.Core.Sharing;

/// <summary>
/// Stopt een kaartje in een link. Het staat achter de <c>#</c>: dat deel stuurt een browser nooit
/// naar de server, dus ook een gedeelde prestatie komt alleen bij de ontvanger terecht.
/// </summary>
public static class ShareCodec
{
    private const int MaxDecodedBytes = 64 * 1024;
    private const int MaxFacts = 12;

    public static string Encode(ShareCard card)
    {
        using var output = new MemoryStream();
        using (var deflate = new DeflateStream(output, CompressionLevel.SmallestSize))
        {
            JsonSerializer.Serialize(deflate, card, RunnersJsonContext.Default.ShareCard);
        }

        return Base64Url.EncodeToString(output.ToArray());
    }

    /// <summary>Leest een kaartje uit een link van een ander; alles wat niet klopt wordt geweigerd.</summary>
    public static bool TryDecode(string? text, [NotNullWhen(true)] out ShareCard? card)
    {
        card = null;
        if (string.IsNullOrEmpty(text) || text.Length > MaxDecodedBytes)
        {
            return false;
        }

        try
        {
            using var input = new DeflateStream(new MemoryStream(Base64Url.DecodeFromChars(text)), CompressionMode.Decompress);
            var buffer = new byte[MaxDecodedBytes + 1];
            var length = input.ReadAtLeast(buffer, buffer.Length, throwOnEndOfStream: false);
            if (length > MaxDecodedBytes)
            {
                return false;
            }

            var decoded = JsonSerializer.Deserialize(buffer.AsSpan(0, length), RunnersJsonContext.Default.ShareCard);
            if (decoded is not { Kind: not null, Title: not null, Facts: not null }
                || decoded.Facts.Count > MaxFacts
                || decoded.Facts.Any(f => f is not { Label: not null, Value: not null }))
            {
                return false;
            }

            if (decoded.Route is not null)
            {
                _ = TrackCodec.Decode(decoded.Route);
            }

            card = decoded;
            return true;
        }
        catch (Exception e) when (e is FormatException or JsonException or InvalidDataException)
        {
            return false;
        }
    }
}
