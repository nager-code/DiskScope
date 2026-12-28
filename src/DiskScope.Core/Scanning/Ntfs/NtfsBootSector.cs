using System.Buffers.Binary;

namespace DiskScope.Core.Scanning.Ntfs;

/// <summary>The first sector of an NTFS volume: the sizes it uses and where its Master File Table starts.</summary>
internal readonly record struct NtfsBootSector(int ClusterSize, int RecordSize, long MftPosition, long VolumeSize)
{
    /// <summary>Enough for the boot sector, and a multiple of the sector size on every drive.</summary>
    public const int ReadLength = 4096;

    public static NtfsBootSector Parse(ReadOnlySpan<byte> sector)
    {
        if (!sector.Slice(3, 8).SequenceEqual("NTFS    "u8)) throw new NtfsFormatException("The volume is not an NTFS volume.");

        var sectorSize = BinaryPrimitives.ReadUInt16LittleEndian(sector[0x0B..]);
        var clusterSize = SizeOf(sector[0x0D], sectorSize);
        var sectors = BinaryPrimitives.ReadInt64LittleEndian(sector[0x28..]);
        var mftCluster = BinaryPrimitives.ReadInt64LittleEndian(sector[0x30..]);
        var recordSize = SizeOf(sector[0x40], clusterSize);

        if (!IsPowerOfTwo(sectorSize, 256, 4096) || !IsPowerOfTwo(clusterSize, 512, 2 * 1024 * 1024)
            || !IsPowerOfTwo(recordSize, 512, 64 * 1024) || sectors <= 0 || sectors > long.MaxValue / sectorSize
            || mftCluster <= 0 || mftCluster >= sectors * sectorSize / clusterSize)
        {
            throw new NtfsFormatException("The boot sector of the volume is damaged.");
        }
        return new NtfsBootSector(clusterSize, recordSize, mftCluster * clusterSize, sectors * sectorSize);
    }

    /// <summary>A count of units, or, from 0x80 on, the size itself as a negative power of two.</summary>
    private static int SizeOf(byte value, int unit) =>
        value < 0x80 ? value * unit : 1 << Math.Min(30, 256 - value);

    private static bool IsPowerOfTwo(int value, int min, int max) => value >= min && value <= max && int.IsPow2(value);
}
