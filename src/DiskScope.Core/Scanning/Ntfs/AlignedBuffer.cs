using System.Runtime.InteropServices;

namespace DiskScope.Core.Scanning.Ntfs;

/// <summary>Memory that a drive can write to directly: it has to start at a multiple of the sector size.</summary>
internal static class AlignedBuffer
{
    /// <summary>The sector size of current drives; older ones have 512 bytes, which this is a multiple of.</summary>
    public const int Alignment = 4096;

    public static Memory<byte> Allocate(int length)
    {
        var array = GC.AllocateUninitializedArray<byte>(length + Alignment, pinned: true);
        var address = (long)Marshal.UnsafeAddrOfPinnedArrayElement(array, 0);
        return array.AsMemory((int)(-address & (Alignment - 1)), length);
    }

    public static unsafe bool IsAligned(ReadOnlySpan<byte> buffer)
    {
        fixed (byte* start = buffer) return ((long)start & (Alignment - 1)) == 0;
    }
}
