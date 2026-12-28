using System.Text;

namespace RunnersApp.Core.Tracks;

/// <summary>
/// Compacte tekstvorm van een spoor: verschillen tussen punten als getallen van variabele lengte,
/// zoals Googles polyline maar met hoogte, tijd, hartslag en segmenten. Ongeveer 10 tekens per punt.
/// </summary>
public static class TrackCodec
{
    private const int MaxPoints = 500_000;
    private const long ElevationFlag = 1;
    private const long TimeFlag = 2;
    private const long CoarseFlag = 4;
    private const long HeartRateFlag = 8;

    /// <param name="track">Het spoor.</param>
    /// <param name="locationOnly">Alleen de lijn, op ongeveer een meter nauwkeurig: voor delen.</param>
    public static string Encode(Track track, bool locationOnly = false)
    {
        var points = track.Points;
        var elevation = track.HasElevation && !locationOnly;
        var time = track.HasTime && !locationOnly;
        var heartRate = track.HasHeartRate && !locationOnly;
        var precision = locationOnly ? 1e5 : 1e6;
        var output = new StringBuilder(points.Count * 10);

        Write(output, (elevation ? ElevationFlag : 0) | (time ? TimeFlag : 0) | (locationOnly ? CoarseFlag : 0) | (heartRate ? HeartRateFlag : 0));
        Write(output, points.Count);

        int[] segments = [.. Enumerable.Range(0, points.Count).Where(i => points[i].StartsSegment)];
        Write(output, segments.Length);
        foreach (var index in segments)
        {
            Write(output, index);
        }

        long lastLatitude = 0, lastLongitude = 0, lastElevation = 0, lastTime = 0, lastHeartRate = 0;
        foreach (var point in points)
        {
            WriteDelta(output, (long)Math.Round(point.Latitude * precision), ref lastLatitude);
            WriteDelta(output, (long)Math.Round(point.Longitude * precision), ref lastLongitude);
            if (elevation)
            {
                WriteDelta(output, (long)Math.Round(point.Elevation!.Value * 10), ref lastElevation);
            }

            if (time)
            {
                WriteDelta(output, point.Time!.Value.ToUnixTimeMilliseconds(), ref lastTime);
            }

            if (heartRate)
            {
                // Een horloge slaat soms een meting over; 0 is geen hartslag en betekent dus onbekend.
                WriteDelta(output, point.HeartRate ?? 0, ref lastHeartRate);
            }
        }

        return output.ToString();
    }

    /// <exception cref="FormatException">De tekst is geen geldig spoor.</exception>
    public static Track Decode(string text)
    {
        var position = 0;
        var flags = Read(text, ref position);
        var count = Read(text, ref position);
        var segmentCount = Read(text, ref position);
        if (flags is < 0 or > 15 || count is < 0 or > MaxPoints || segmentCount < 0 || segmentCount > count)
        {
            throw new FormatException("Ongeldig spoor.");
        }

        var segments = new HashSet<long>();
        for (var i = 0; i < segmentCount; i++)
        {
            segments.Add(Read(text, ref position));
        }

        var precision = (flags & CoarseFlag) != 0 ? 1e5 : 1e6;
        var points = new List<TrackPoint>();
        long latitude = 0, longitude = 0, elevation = 0, time = 0, heartRate = 0;
        for (var i = 0; i < count; i++)
        {
            latitude += Read(text, ref position);
            longitude += Read(text, ref position);
            if (!Geo.IsValid(latitude / precision, longitude / precision))
            {
                throw new FormatException("Ongeldige coördinaten.");
            }

            if ((flags & ElevationFlag) != 0)
            {
                elevation += Read(text, ref position);
            }

            if ((flags & TimeFlag) != 0)
            {
                time += Read(text, ref position);
            }

            if ((flags & HeartRateFlag) != 0)
            {
                heartRate += Read(text, ref position);
                if (heartRate is < 0 or > Activities.HeartRate.Highest)
                {
                    throw new FormatException("Ongeldige hartslag.");
                }
            }

            points.Add(new TrackPoint(
                latitude / precision,
                longitude / precision,
                (flags & ElevationFlag) != 0 ? elevation / 10d : null,
                (flags & TimeFlag) != 0 ? ToTime(time) : null,
                segments.Contains(i),
                heartRate > 0 ? (int)heartRate : null));
        }

        return new Track(points);
    }

    private static DateTimeOffset ToTime(long milliseconds)
    {
        try
        {
            return DateTimeOffset.FromUnixTimeMilliseconds(milliseconds);
        }
        catch (ArgumentOutOfRangeException e)
        {
            throw new FormatException("Ongeldige tijd.", e);
        }
    }

    private static void WriteDelta(StringBuilder output, long value, ref long last)
    {
        Write(output, value - last);
        last = value;
    }

    private static void Write(StringBuilder output, long value)
    {
        var bits = (ulong)((value << 1) ^ (value >> 63));
        while (bits >= 0x20)
        {
            output.Append((char)((0x20 | (bits & 0x1f)) + 63));
            bits >>= 5;
        }

        output.Append((char)(bits + 63));
    }

    private static long Read(string text, ref int position)
    {
        ulong bits = 0;
        for (var shift = 0; shift < 65; shift += 5)
        {
            if (position >= text.Length || text[position] is < (char)63 or > (char)126)
            {
                throw new FormatException("Het spoor is afgebroken of beschadigd.");
            }

            var chunk = (ulong)(text[position++] - 63);
            bits |= (chunk & 0x1f) << shift;
            if (chunk < 0x20)
            {
                return (long)(bits >> 1) ^ -(long)(bits & 1);
            }
        }

        throw new FormatException("Het spoor bevat een te groot getal.");
    }
}
