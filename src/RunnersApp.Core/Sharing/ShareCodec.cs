using System.Buffers.Text;
using System.Diagnostics.CodeAnalysis;
using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using RunnersApp.Core.Storage;
using RunnersApp.Core.Tracks;

namespace RunnersApp.Core.Sharing;

/// <summary>
/// Stopt een kaartje of een groepsloop in een link. Het staat achter de <c>#</c>: dat deel stuurt een browser nooit
/// naar de server, dus ook een gedeelde prestatie komt alleen bij de ontvanger terecht.
/// </summary>
public static class ShareCodec
{
    private const int MaxDecodedBytes = 64 * 1024;
    private const int MaxFacts = 12;

    /// <summary>Het adres van de pagina om mee te doen; daarachter staat de groepsloop zelf.</summary>
    public const string GroupPage = "meedoen";

    public static string Encode(ShareCard card) => Pack(card, RunnersJsonContext.Default.ShareCard);

    public static string EncodeGroup(GroupRun group) => Pack(group, RunnersJsonContext.Default.GroupRun);

    /// <summary>Leest een kaartje uit een link van een ander; alles wat niet klopt wordt geweigerd.</summary>
    public static bool TryDecode(string? text, [NotNullWhen(true)] out ShareCard? card)
    {
        card = Unpack(text, RunnersJsonContext.Default.ShareCard, IsValid);
        return card is not null;
    }

    /// <summary>Leest een groepsloop uit een link van een ander; alles wat niet klopt wordt geweigerd.</summary>
    public static bool TryDecodeGroup(string? text, [NotNullWhen(true)] out GroupRun? group)
    {
        group = Unpack(text, RunnersJsonContext.Default.GroupRun, IsValid);
        return group is not null;
    }

    /// <summary>Zoekt de groepsloop in een geplakt bericht: rond de link mag andere tekst staan.</summary>
    public static bool TryFindGroup(string? message, [NotNullWhen(true)] out GroupRun? group)
    {
        const string mark = GroupPage + "#";
        var start = message?.IndexOf(mark, StringComparison.Ordinal) ?? -1;
        var code = start < 0 ? "" : string.Concat(message![(start + mark.Length)..].TakeWhile(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_'));
        return TryDecodeGroup(code, out group);
    }

    private static bool IsValid(ShareCard card)
    {
        if (card is not { Kind: not null, Title: not null, Facts: not null }
            || card.Facts.Count > MaxFacts
            || card.Facts.Any(f => f is not { Label: not null, Value: not null }))
        {
            return false;
        }

        if (card.Route is not null)
        {
            _ = TrackCodec.Decode(card.Route);
        }

        return true;
    }

    private static bool IsValid(GroupRun group) =>
        group is { Plan: { Name: not null, IsValid: true }, StartedAt.Year: >= 2020 and < 2200 }
        && GroupRun.Supports(group.Plan)
        && (group.Route is null || TrackCodec.Decode(group.Route).Points.Count > 1);

    private static string Pack<T>(T value, JsonTypeInfo<T> type)
    {
        using var output = new MemoryStream();
        using (var deflate = new DeflateStream(output, CompressionLevel.SmallestSize))
        {
            JsonSerializer.Serialize(deflate, value, type);
        }

        return Base64Url.EncodeToString(output.ToArray());
    }

    private static T? Unpack<T>(string? text, JsonTypeInfo<T> type, Func<T, bool> isValid)
        where T : class
    {
        if (string.IsNullOrEmpty(text) || text.Length > MaxDecodedBytes)
        {
            return null;
        }

        try
        {
            using var input = new DeflateStream(new MemoryStream(Base64Url.DecodeFromChars(text)), CompressionMode.Decompress);
            var buffer = new byte[MaxDecodedBytes + 1];
            var length = input.ReadAtLeast(buffer, buffer.Length, throwOnEndOfStream: false);
            return length <= MaxDecodedBytes && JsonSerializer.Deserialize(buffer.AsSpan(0, length), type) is { } value && isValid(value)
                ? value
                : null;
        }
        catch (Exception e) when (e is FormatException or JsonException or InvalidDataException)
        {
            return null;
        }
    }
}
