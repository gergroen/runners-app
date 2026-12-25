using Microsoft.JSInterop;

namespace RunnersApp.Web.Services;

/// <summary>
/// Leest een gekozen bestand in stukken en op elke plek. <c>IBrowserFile</c> kan alleen van voor naar
/// achter, terwijl de inhoudsopgave van een zip-bestand achteraan staat.
/// </summary>
internal sealed class PickedFileStream(IJSObjectReference module, PickedFile file) : Stream
{
    private const int ChunkSize = 1024 * 1024;

    private byte[] _chunk = [];
    private long _chunkStart = -1;

    public override bool CanRead => true;

    public override bool CanSeek => true;

    public override bool CanWrite => false;

    public override long Length => file.Size;

    public override long Position { get; set; }

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        if (Position >= Length || buffer.IsEmpty)
        {
            return 0;
        }

        // Vaste grenzen: ook achteruit zoeken blijft dan meestal binnen hetzelfde stuk.
        var start = Position - (Position % ChunkSize);
        if (start != _chunkStart)
        {
            _chunk = await module.InvokeAsync<byte[]>("readBlob", cancellationToken, file.Content, start, Math.Min(start + ChunkSize, Length));
            _chunkStart = start;
        }

        var available = _chunk.AsMemory((int)(Position - start));
        var count = Math.Min(available.Length, buffer.Length);
        available[..count].CopyTo(buffer);
        Position += count;
        return count;
    }

    public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
        ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

    public override int Read(byte[] buffer, int offset, int count) =>
        throw new NotSupportedException("De browser geeft bestanden alleen asynchroon.");

    public override long Seek(long offset, SeekOrigin origin) => Position = origin switch
    {
        SeekOrigin.Current => Position + offset,
        SeekOrigin.End => Length + offset,
        _ => offset,
    };

    public override void Flush()
    {
    }

    public override void SetLength(long value) => throw new NotSupportedException();

    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    public override async ValueTask DisposeAsync()
    {
        await file.Content.DisposeAsync();
        await base.DisposeAsync();
    }
}
