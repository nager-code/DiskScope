namespace DiskScope.Core.Scanning.Ntfs;

/// <summary>The raw contents of a volume. Used by several threads at the same time.</summary>
public interface IVolumeReader : IDisposable
{
    /// <summary>Fills the buffer from a position. Position and length are multiples of the sector size.</summary>
    /// <exception cref="IOException">The volume ends before the buffer is full, or cannot be read.</exception>
    void ReadExactly(Span<byte> buffer, long position);
}
