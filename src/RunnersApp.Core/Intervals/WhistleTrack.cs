using System.Buffers.Binary;

namespace RunnersApp.Core.Intervals;

/// <summary>Een fluitje met de stilte erna.</summary>
/// <param name="Sound">Het geluid, 16 bits per meting.</param>
/// <param name="QuietBytes">Aantal bytes stilte tot het volgende fluitje.</param>
public sealed record WhistleCue(byte[] Sound, int QuietBytes);

/// <summary>
/// Een heel schema als een doorlopend WAV-geluid. Met het scherm op slot staan de klokken van een webapp
/// stil, maar geluid dat al speelt gaat door. De stilte wordt niet uitgeschreven: een uur is ongeveer
/// 80 MB, terwijl het steeds hetzelfde stukje is. Wie het afspeelt, plakt de delen aan elkaar.
/// </summary>
public sealed class WhistleTrack
{
    public const int SampleRate = Whistle.SampleRate / 2;

    /// <summary>Langer wordt het bestand te groot voor een telefoon.</summary>
    public static readonly TimeSpan MaxLength = TimeSpan.FromHours(3);

    private const int BytesPerSample = 2;
    private const int TailSeconds = 1;

    private WhistleTrack(byte[] header, IReadOnlyList<WhistleCue> cues) => (Header, Cues) = (header, cues);

    public byte[] Header { get; }

    public IReadOnlyList<WhistleCue> Cues { get; }

    /// <summary>
    /// Tien seconden "stilte": een bromtoon van 40 Hz, veel te zacht om te horen. Een browser kan een
    /// pagina die niets laat horen stilzetten, en dan zou het volgende fluitje niet komen.
    /// </summary>
    public static byte[] Quiet { get; } = ToBytes(
        [.. Enumerable.Range(0, 10 * SampleRate).Select(i => (float)(0.0015 * Math.Sin(Math.Tau * 40 * i / SampleRate)))]);

    /// <summary>Kan dit schema met het scherm op slot? Een blok op afstand heeft GPS of een tik nodig.</summary>
    public static bool Supports(IntervalPlan plan) => plan.TotalTime is { } total && total <= MaxLength;

    public static WhistleTrack For(IntervalPlan plan)
    {
        if (!Supports(plan))
        {
            throw new ArgumentException("Dit schema heeft blokken op afstand of is te lang.", nameof(plan));
        }

        var cues = new List<WhistleCue>();
        var sounds = new Dictionary<float[], byte[]>();
        var start = TimeSpan.Zero;
        var position = 0;
        foreach (var step in plan.Steps())
        {
            // Steeds vanaf het begin gerekend, zodat afronding zich niet opstapelt.
            start += step.Block.Duration!.Value;
            var next = (int)Math.Round(start.TotalSeconds * SampleRate) * BytesPerSample;
            Add(step, next - position);
            position = next;
        }

        Add(null, Sound(null).Length + (TailSeconds * SampleRate * BytesPerSample));
        return new WhistleTrack(CreateHeader(cues.Sum(c => c.Sound.Length + c.QuietBytes)), cues);

        void Add(IntervalStep? step, int length)
        {
            var sound = Sound(step);
            cues.Add(new WhistleCue(sound, length - sound.Length));
        }

        // Er zijn maar drie signalen; elk blok met hetzelfde signaal deelt dezelfde bytes.
        byte[] Sound(IntervalStep? step)
        {
            var samples = Whistle.For(step);
            if (!sounds.TryGetValue(samples, out var bytes))
            {
                // Elke tweede meting: ruim genoeg voor deze toonhoogte, en de helft van de grootte.
                bytes = ToBytes([.. samples.Where((_, i) => i % 2 == 0)]);
                sounds.Add(samples, bytes);
            }

            return bytes;
        }
    }

    private static byte[] ToBytes(float[] samples)
    {
        var bytes = new byte[samples.Length * BytesPerSample];
        for (var i = 0; i < samples.Length; i++)
        {
            BinaryPrimitives.WriteInt16LittleEndian(bytes.AsSpan(i * BytesPerSample), (short)Math.Round(samples[i] * short.MaxValue));
        }

        return bytes;
    }

    private static byte[] CreateHeader(int dataLength)
    {
        var header = new byte[44];
        "RIFF"u8.CopyTo(header);
        BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(4), 36 + dataLength);
        "WAVEfmt "u8.CopyTo(header.AsSpan(8));
        BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(16), 16);
        BinaryPrimitives.WriteInt16LittleEndian(header.AsSpan(20), 1);
        BinaryPrimitives.WriteInt16LittleEndian(header.AsSpan(22), 1);
        BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(24), SampleRate);
        BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(28), SampleRate * BytesPerSample);
        BinaryPrimitives.WriteInt16LittleEndian(header.AsSpan(32), BytesPerSample);
        BinaryPrimitives.WriteInt16LittleEndian(header.AsSpan(34), 8 * BytesPerSample);
        "data"u8.CopyTo(header.AsSpan(36));
        BinaryPrimitives.WriteInt32LittleEndian(header.AsSpan(40), dataLength);
        return header;
    }
}
