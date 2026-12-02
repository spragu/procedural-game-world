using System.Buffers.Binary;

namespace ProceduralWorld.Core.Archive;

/// <summary>Streams ZIP payloads and normalizes the central directory's platform metadata.</summary>
internal sealed class WorldArchiveZipOutput(Stream destination) : Stream
{
    private MemoryStream? _directory;

    public override bool CanRead => false;
    public override bool CanSeek => false;
    public override bool CanWrite => destination.CanWrite;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
    public override void Flush() => destination.Flush();
    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => Write(buffer.AsSpan(offset, count));
    public override void Write(ReadOnlySpan<byte> buffer) => ((Stream?)_directory ?? destination).Write(buffer);

    public void BeginDirectory() => _directory = new MemoryStream();

    public void CompleteDirectory()
    {
        var directory = _directory ?? throw new InvalidOperationException("ZIP directory was not started.");
        var bytes = directory.GetBuffer().AsSpan(0, checked((int)directory.Length));
        int position = 0;
        while (bytes.Length - position >= 46 &&
            BinaryPrimitives.ReadUInt32LittleEndian(bytes[position..]) == 0x02014b50)
        {
            var record = bytes[position..];
            record[5] = 0; // ZIP creator platform, regardless of the host OS.
            record.Slice(38, 4).Clear(); // External file attributes carry OS-specific permission bits.
            position += 46 + BinaryPrimitives.ReadUInt16LittleEndian(record[28..]) +
                BinaryPrimitives.ReadUInt16LittleEndian(record[30..]) +
                BinaryPrimitives.ReadUInt16LittleEndian(record[32..]);
        }
        if (position == 0 || bytes.Length - position < 22 ||
            BinaryPrimitives.ReadUInt32LittleEndian(bytes[position..]) is not (0x06054b50 or 0x06064b50))
            throw new InvalidDataException("Cannot normalize the ZIP central directory.");
        destination.Write(bytes);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
            _directory?.Dispose();
        base.Dispose(disposing);
    }
}
