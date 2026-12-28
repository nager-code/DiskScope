using Microsoft.Win32.SafeHandles;

namespace DiskScope.Core.Scanning.Ntfs;

/// <summary>
/// Reads a volume past the file cache, for a handle opened that way. Such reads have to begin and end at sectors, in
/// position, length and memory. Anything else is read through a buffer of its own, which is slower.
/// </summary>
public sealed class DirectVolumeReader(SafeFileHandle handle) : IVolumeReader
{
    private const int DetourLength = 256 * 1024;

    public void ReadExactly(Span<byte> buffer, long position)
    {
        if (position % AlignedBuffer.Alignment == 0 && AlignedBuffer.IsAligned(buffer))
        {
            var length = buffer.Length - buffer.Length % AlignedBuffer.Alignment;
            var done = 0;
            while (done < length)
            {
                var read = RandomAccess.Read(handle, buffer[done..length], position + done);
                // After a short read the rest does not begin at a sector any more
                if (read == 0 || read % AlignedBuffer.Alignment != 0) break;
                done += read;
            }
            buffer = buffer[done..];
            position += done;
        }
        if (!buffer.IsEmpty) ReadWithDetour(buffer, position);
    }

    private void ReadWithDetour(Span<byte> buffer, long position)
    {
        var skip = (int)(position % AlignedBuffer.Alignment);
        var needed = Math.Min((long)skip + buffer.Length + AlignedBuffer.Alignment - 1, DetourLength);
        var detour = AlignedBuffer.Allocate((int)(needed - needed % AlignedBuffer.Alignment)).Span;
        while (!buffer.IsEmpty)
        {
            skip = (int)(position % AlignedBuffer.Alignment);
            var read = RandomAccess.Read(handle, detour, position - skip) - skip;
            if (read <= 0) throw new EndOfStreamException("The volume ends too early.");
            var length = Math.Min(read, buffer.Length);
            detour.Slice(skip, length).CopyTo(buffer);
            buffer = buffer[length..];
            position += length;
        }
    }

    public void Dispose() => handle.Dispose();
}
