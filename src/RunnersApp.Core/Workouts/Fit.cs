using System.Buffers.Binary;
using RunnersApp.Core.Activities;
using RunnersApp.Core.Tracks;

namespace RunnersApp.Core.Workouts;

/// <summary>
/// Leest trainingen uit FIT, het bestandsformaat van Garmin, Coros, Suunto, Wahoo en andere horloges.
/// Formaat: https://developer.garmin.com/fit/protocol/. Alleen de velden die de app gebruikt; de
/// tests vergelijken met de officiele SDK, die te groot is om mee te sturen naar de browser.
/// </summary>
public static class Fit
{
    private const int FileIdMessage = 0;
    private const int SessionMessage = 18;
    private const int RecordMessage = 20;
    private const int EventMessage = 21;
    private const int TimestampField = 253;
    private const int ActivityFile = 4;

    private static readonly DateTimeOffset Epoch = new(1989, 12, 31, 0, 0, 0, TimeSpan.Zero);

    public static bool IsFit(ReadOnlySpan<byte> file) => file.Length >= 14 && file.Slice(8, 4).SequenceEqual(".FIT"u8);

    /// <returns>De trainingen; leeg als het een ander soort FIT-bestand is, zoals instellingen of slaap.</returns>
    /// <exception cref="ImportException">Het bestand is beschadigd; de melding is voor de gebruiker.</exception>
    public static IReadOnlyList<Workout> Read(ReadOnlySpan<byte> file)
    {
        if (!IsFit(file))
        {
            throw new ImportException("Dit is geen FIT-bestand.");
        }

        int headerSize = file[0];
        var dataSize = BinaryPrimitives.ReadUInt32LittleEndian(file[4..]);
        if (headerSize < 12 || headerSize + dataSize > file.Length)
        {
            throw Damaged();
        }

        var reader = new Reader(file.Slice(headerSize, (int)dataSize));
        var definitions = new Definition?[16];
        var fields = new Dictionary<int, long>();
        var samples = new List<Sample>();
        var sessions = new List<Session>();
        var lastTimestamp = 0L;
        var resumed = false;
        while (!reader.AtEnd)
        {
            var header = reader.Byte();
            var hasShortTimestamp = (header & 0x80) != 0;
            if (!hasShortTimestamp && (header & 0x40) != 0)
            {
                definitions[header & 0x0F] = ReadDefinition(ref reader, hasDeveloperFields: (header & 0x20) != 0);
                continue;
            }

            var definition = definitions[hasShortTimestamp ? (header >> 5) & 0x03 : header & 0x0F] ?? throw Damaged();
            ReadFields(ref reader, definition, fields);
            if (hasShortTimestamp)
            {
                // Alleen de laatste vijf bits van de tijd; een lagere waarde betekent dat er een doorloop was.
                var offset = header & 0x1F;
                fields[TimestampField] = lastTimestamp + ((offset - lastTimestamp) & 0x1F);
            }

            lastTimestamp = fields.GetValueOrDefault(TimestampField, lastTimestamp);
            switch (definition.Message)
            {
                case FileIdMessage when fields.TryGetValue(0, out var type) && type != ActivityFile:
                    return [];
                case EventMessage when fields.GetValueOrDefault(0, -1) == 0 && fields.GetValueOrDefault(1, -1) == 0:
                    // Timer gestart: na een pauze begint een nieuw stuk.
                    resumed = samples.Count > 0;
                    break;
                case RecordMessage when Time(fields, TimestampField) is { } time:
                    samples.Add(new Sample(time, Position(fields), Elevation(fields), fields.GetValueOrDefault(3), resumed));
                    resumed = false;
                    break;
                case SessionMessage:
                    sessions.Add(ReadSession(fields));
                    break;
            }
        }

        // Een multisport-bestand bevat meerdere sessies; zonder sessie (afgebroken) telt alles als een.
        return sessions.Count <= 1
            ? [.. ToWorkout(sessions.Count == 1 ? sessions[0] : new Session(), samples)]
            : [.. sessions.SelectMany(s => ToWorkout(s, samples.Where(x => x.Time >= s.Start && x.Time <= s.End)))];
    }

    private static IEnumerable<Workout> ToWorkout(Session session, IEnumerable<Sample> all)
    {
        List<Sample> samples = [.. all];
        var points = new List<TrackPoint>();
        var startsSegment = false;
        foreach (var sample in samples)
        {
            startsSegment |= sample.AfterPause && points.Count > 0;
            if (sample.Position is var (latitude, longitude))
            {
                points.Add(new TrackPoint(latitude, longitude, sample.Elevation, sample.Time, startsSegment, HeartRate.Beat(sample.HeartRate)));
                startsSegment = false;
            }
        }

        var heartRate = session.HeartRate ?? HeartRate.From(samples.Select(s => (double)s.HeartRate));
        if (points.Count > 1)
        {
            yield return Workout.FromTrack(new Track(TrackEditing.FillElevation(points)), null, session.Sport, heartRate);
        }
        else if (session is { Start: { } start, Duration.Ticks: > 0 })
        {
            yield return new Workout
            {
                Sport = session.Sport,
                StartedAt = start,
                DistanceMeters = session.DistanceMeters,
                Duration = session.Duration,
                Elapsed = session.Elapsed,
                HeartRate = heartRate,
            };
        }
    }

    private static Session ReadSession(Dictionary<int, long> fields)
    {
        const int TreadmillSubSport = 1;
        return new Session
        {
            Start = Time(fields, 2),
            End = Time(fields, TimestampField),
            Sport = (fields.GetValueOrDefault(5), fields.GetValueOrDefault(6)) switch
            {
                (1, _) or (_, TreadmillSubSport) => Sport.Running,
                (0 or 254, _) => Sport.Unknown,
                _ => Sport.Other,
            },
            Elapsed = fields.TryGetValue(7, out var elapsed) ? TimeSpan.FromMilliseconds(elapsed) : null,
            Duration = TimeSpan.FromMilliseconds(fields.GetValueOrDefault(8)),
            DistanceMeters = fields.GetValueOrDefault(9) / 100d,
            HeartRate = fields.TryGetValue(16, out var average) && fields.TryGetValue(17, out var max)
                ? new HeartRate((int)average, (int)max)
                : null,
        };
    }

    // Kleine waarden tellen vanaf het aanzetten van het horloge en zeggen niets over de datum.
    private static DateTimeOffset? Time(Dictionary<int, long> fields, int field) =>
        fields.TryGetValue(field, out var seconds) && seconds >= 0x10000000 ? Epoch.AddSeconds(seconds) : null;

    private static (double Latitude, double Longitude)? Position(Dictionary<int, long> fields)
    {
        const double DegreesPerSemicircle = 180d / (1L << 31);
        if (!fields.TryGetValue(0, out var latitude) || !fields.TryGetValue(1, out var longitude))
        {
            return null;
        }

        var position = (latitude * DegreesPerSemicircle, longitude * DegreesPerSemicircle);
        return Geo.IsValid(position.Item1, position.Item2) ? position : null;
    }

    private static double? Elevation(Dictionary<int, long> fields) =>
        fields.TryGetValue(78, out var value) || fields.TryGetValue(2, out value) ? (value / 5d) - 500 : null;

    private static Definition ReadDefinition(ref Reader reader, bool hasDeveloperFields)
    {
        _ = reader.Byte();
        var isBigEndian = reader.Byte() == 1;
        var number = reader.Take(2);
        var message = isBigEndian ? BinaryPrimitives.ReadUInt16BigEndian(number) : BinaryPrimitives.ReadUInt16LittleEndian(number);
        var fields = new Field[reader.Byte()];
        for (var i = 0; i < fields.Length; i++)
        {
            fields[i] = new Field(reader.Byte(), reader.Byte(), reader.Byte());
        }

        var developerSize = 0;
        for (var i = hasDeveloperFields ? reader.Byte() : 0; i > 0; i--)
        {
            _ = reader.Byte();
            developerSize += reader.Byte();
            _ = reader.Byte();
        }

        return new Definition(message, isBigEndian, fields, developerSize);
    }

    private static void ReadFields(ref Reader reader, Definition definition, Dictionary<int, long> values)
    {
        values.Clear();
        foreach (var field in definition.Fields)
        {
            if (Value(reader.Take(field.Size), field.Type, definition.IsBigEndian) is { } value)
            {
                values[field.Number] = value;
            }
        }

        _ = reader.Take(definition.DeveloperSize);
    }

    /// <returns><c>null</c> voor teksten, lijsten en de waarde waarmee het horloge "onbekend" aangeeft.</returns>
    private static long? Value(ReadOnlySpan<byte> data, byte type, bool isBigEndian) => (type & 0x1F, data.Length) switch
    {
        (0x00 or 0x02, 1) => Known(data[0], byte.MaxValue),
        (0x01, 1) => Known((sbyte)data[0], sbyte.MaxValue),
        (0x03, 2) => Known(isBigEndian ? BinaryPrimitives.ReadInt16BigEndian(data) : BinaryPrimitives.ReadInt16LittleEndian(data), short.MaxValue),
        (0x04, 2) => Known(isBigEndian ? BinaryPrimitives.ReadUInt16BigEndian(data) : BinaryPrimitives.ReadUInt16LittleEndian(data), ushort.MaxValue),
        (0x05, 4) => Known(isBigEndian ? BinaryPrimitives.ReadInt32BigEndian(data) : BinaryPrimitives.ReadInt32LittleEndian(data), int.MaxValue),
        (0x06, 4) => Known(isBigEndian ? BinaryPrimitives.ReadUInt32BigEndian(data) : BinaryPrimitives.ReadUInt32LittleEndian(data), uint.MaxValue),
        _ => null,
    };

    private static long? Known(long value, long unknown) => value == unknown ? null : value;

    private static ImportException Damaged() => new("Dit FIT-bestand is beschadigd of niet compleet.");

    private readonly record struct Field(byte Number, byte Size, byte Type);

    private sealed record Definition(int Message, bool IsBigEndian, Field[] Fields, int DeveloperSize);

    private readonly record struct Sample(
        DateTimeOffset Time,
        (double Latitude, double Longitude)? Position,
        double? Elevation,
        long HeartRate,
        bool AfterPause);

    private sealed record Session
    {
        public DateTimeOffset? Start { get; init; }

        public DateTimeOffset? End { get; init; }

        public Sport Sport { get; init; }

        public TimeSpan? Elapsed { get; init; }

        public TimeSpan Duration { get; init; }

        public double DistanceMeters { get; init; }

        public HeartRate? HeartRate { get; init; }
    }

    private ref struct Reader(ReadOnlySpan<byte> data)
    {
        private ReadOnlySpan<byte> _rest = data;

        public readonly bool AtEnd => _rest.IsEmpty;

        public byte Byte() => Take(1)[0];

        public ReadOnlySpan<byte> Take(int count)
        {
            if (count > _rest.Length)
            {
                throw Damaged();
            }

            var taken = _rest[..count];
            _rest = _rest[count..];
            return taken;
        }
    }
}
