using System.IO.Compression;
using System.Runtime.CompilerServices;
using RunnersApp.Core.Tracks;

namespace RunnersApp.Core.Workouts;

/// <summary>Een gelezen training, of de reden waarom een bestand niet lukte.</summary>
public sealed record ImportResult(string FileName, Workout? Workout, string? Error = null);

/// <summary>Leest trainingen en routes uit elk ondersteund bestand; de inhoud telt, niet de extensie.</summary>
public static class WorkoutFiles
{
    public const string Extensions = ".fit,.gpx,.tcx,.zip,.gz,.xml";

    private const int MaxFileSize = 100 * 1024 * 1024;
    private const string Unsupported = "Dit bestand kan de app niet lezen. Kies een FIT-, GPX-, TCX- of ZIP-bestand.";

    /// <param name="fileName">Naam van het bestand, voor meldingen.</param>
    /// <param name="stream">
    /// De inhoud, met <see cref="Stream.CanSeek"/>. Moet open blijven tot alle sporen geladen zijn.
    /// </param>
    /// <param name="cancellationToken">Stopt het lezen.</param>
    /// <exception cref="ImportException">Het bestand als geheel is niet te lezen.</exception>
    public static async IAsyncEnumerable<ImportResult> ReadAsync(
        string fileName,
        Stream stream,
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var start = new byte[4];
        _ = await stream.ReadAtLeastAsync(start, start.Length, throwOnEndOfStream: false, cancellationToken);
        stream.Position = 0;
        if (!IsZip(start))
        {
            foreach (var result in await ReadFileAsync(fileName, stream, cancellationToken))
            {
                yield return result.Workout is null && result.Error is null
                    ? result with { Error = "In dit bestand staat geen training of route." }
                    : result;
            }

            yield break;
        }

        var isEmpty = true;
        await foreach (var result in ReadZipAsync(fileName, stream, isNested: false, cancellationToken))
        {
            isEmpty = false;
            yield return result;
        }

        if (isEmpty)
        {
            yield return new ImportResult(fileName, null, "In dit zip-bestand staan geen trainingen of routes.");
        }
    }

    private static async IAsyncEnumerable<ImportResult> ReadZipAsync(
        string fileName,
        Stream stream,
        bool isNested,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        // Bewust niet opruimen: de routes van Apple Gezondheid worden pas bij het bewaren gelezen.
        var archive = await OpenZipAsync(stream, cancellationToken);
        if (await AppleHealth.FindExportAsync(archive, cancellationToken) is { } export)
        {
            await foreach (var workout in AppleHealth.ReadAsync(archive, export, cancellationToken))
            {
                yield return new ImportResult(fileName, workout);
            }

            yield break;
        }

        foreach (var entry in archive.Entries.Where(e => IsCandidate(e, isNested)))
        {
            if (entry.Name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
            {
                // De export van een heel Garmin-account is een zip met zips.
                await foreach (var result in ReadZipAsync(entry.Name, await ExtractAsync(entry, cancellationToken), isNested: true, cancellationToken))
                {
                    yield return result;
                }

                continue;
            }

            foreach (var result in await ReadEntryAsync(entry, cancellationToken))
            {
                if (result.Workout is not null || result.Error is not null)
                {
                    yield return result with { Workout = result.Workout is null ? null : await CompactAsync(result.Workout) };
                }
            }
        }
    }

    private static bool IsCandidate(ZipArchiveEntry entry, bool isNested)
    {
        // Mac voegt schaduwbestanden toe met dezelfde extensie.
        if (entry.Name.StartsWith("._", StringComparison.Ordinal))
        {
            return false;
        }

        var name = entry.Name.EndsWith(".gz", StringComparison.OrdinalIgnoreCase) ? entry.Name[..^3] : entry.Name;
        return Path.GetExtension(name).ToUpperInvariant() switch
        {
            ".FIT" or ".GPX" or ".TCX" => true,
            ".ZIP" => !isNested,
            _ => false,
        };
    }

    private static async Task<ZipArchive> OpenZipAsync(Stream stream, CancellationToken cancellationToken)
    {
        try
        {
            return await ZipArchive.CreateAsync(stream, ZipArchiveMode.Read, leaveOpen: true, entryNameEncoding: null, cancellationToken);
        }
        catch (InvalidDataException e)
        {
            throw new ImportException("Dit zip-bestand is beschadigd of niet compleet.", e);
        }
    }

    private static async Task<MemoryStream> ExtractAsync(ZipArchiveEntry entry, CancellationToken cancellationToken)
    {
        await using var content = await entry.OpenAsync(cancellationToken);
        return await CopyAsync(content, cancellationToken);
    }

    private static async Task<IReadOnlyList<ImportResult>> ReadEntryAsync(ZipArchiveEntry entry, CancellationToken cancellationToken)
    {
        await using var content = await entry.OpenAsync(cancellationToken);
        return await ReadFileAsync(entry.Name, content, cancellationToken);
    }

    /// <returns>Een resultaat zonder training en zonder fout als het bestand iets anders bevat, zoals slaap.</returns>
    private static async Task<IReadOnlyList<ImportResult>> ReadFileAsync(string fileName, Stream content, CancellationToken cancellationToken)
    {
        try
        {
            using var file = await CopyAsync(content, cancellationToken);
            var name = fileName;
            var data = file;
            if (file.Length > 2 && file.GetBuffer() is [0x1F, 0x8B, ..])
            {
                await using var unpacked = new GZipStream(file, CompressionMode.Decompress);
                data = await CopyAsync(unpacked, cancellationToken);
                name = Path.GetFileNameWithoutExtension(fileName);
            }

            var workouts = Read(name, data);
            return workouts.Count == 0
                ? [new ImportResult(fileName, null)]
                : [.. workouts.Select(w => new ImportResult(fileName, w))];
        }
        catch (ImportException e)
        {
            return [new ImportResult(fileName, null, e.Message)];
        }
        catch (InvalidDataException)
        {
            return [new ImportResult(fileName, null, "Dit bestand is beschadigd of niet compleet.")];
        }
    }

    private static IReadOnlyList<Workout> Read(string fileName, MemoryStream data)
    {
        var bytes = data.GetBuffer().AsSpan(0, (int)data.Length);
        if (Fit.IsFit(bytes))
        {
            return Fit.Read(bytes);
        }

        if (bytes[..Math.Min(bytes.Length, 4096)].IndexOf("HealthData"u8) >= 0)
        {
            throw new ImportException("Kies het hele zip-bestand van Apple Gezondheid; daarin staan ook de routes.");
        }

        if (bytes.IndexOf((byte)'<') is < 0 or > 1024)
        {
            throw new ImportException(Unsupported);
        }

        using var reader = new StreamReader(data);
        var root = SafeXml.Load(reader.ReadToEnd(), Path.GetExtension(fileName).TrimStart('.').ToUpperInvariant());
        switch (root.Name.LocalName)
        {
            case "gpx":
                var gpx = Gpx.Read(root);
                return [Workout.FromTrack(gpx.Track, gpx.Name ?? Path.GetFileNameWithoutExtension(fileName), Sports.FromText(gpx.Sport), gpx.HeartRate)];
            case "TrainingCenterDatabase":
                return Tcx.Read(root);
            default:
                throw new ImportException(Unsupported);
        }
    }

    /// <summary>Vervangt het spoor door de compacte tekstvorm: een zip kan honderden trainingen bevatten.</summary>
    private static async Task<Workout> CompactAsync(Workout workout)
    {
        if (await workout.LoadTrackAsync() is not { } track)
        {
            return workout;
        }

        var text = TrackCodec.Encode(track);
        return workout with { LoadTrackAsync = () => Task.FromResult<Track?>(TrackCodec.Decode(text)) };
    }

    private static async Task<MemoryStream> CopyAsync(Stream source, CancellationToken cancellationToken)
    {
        var copy = new MemoryStream();
        var buffer = new byte[81920];
        while (await source.ReadAsync(buffer, cancellationToken) is > 0 and var read)
        {
            if (copy.Length + read > MaxFileSize)
            {
                throw new ImportException("Dit bestand is te groot. Pak het uit en kies de losse bestanden.");
            }

            copy.Write(buffer, 0, read);
        }

        copy.Position = 0;
        return copy;
    }

    private static bool IsZip(byte[] start) => start is [(byte)'P', (byte)'K', 3, 4];
}
