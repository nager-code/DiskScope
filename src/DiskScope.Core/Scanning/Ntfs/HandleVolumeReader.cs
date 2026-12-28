using Microsoft.Win32.SafeHandles;

namespace DiskScope.Core.Scanning.Ntfs;

/// <summary>Reads a volume, or the image of one, through a file handle.</summary>
public sealed class HandleVolumeReader(SafeFileHandle handle) : IVolumeReader
{
    public void ReadExactly(Span<byte> buffer, long position)
    {
        while (!buffer.IsEmpty)
        {
            var read = RandomAccess.Read(handle, buffer, position);
            if (read == 0) throw new EndOfStreamException("The volume ends too early.");
            buffer = buffer[read..];
            position += read;
        }
    }

    public void Dispose() => handle.Dispose();
}
