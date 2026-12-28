namespace DiskScope.Core.Scanning.Ntfs;

/// <summary>A piece of a file: clusters that lie next to each other on the volume.</summary>
/// <param name="FileCluster">The first cluster, counted within the file.</param>
/// <param name="VolumeCluster">The first cluster on the volume; -1 for a hole.</param>
/// <param name="Count">The number of clusters.</param>
internal readonly record struct DataRun(long FileCluster, long VolumeCluster, long Count)
{
    /// <summary>
    /// Decodes a run list. Each entry starts with a byte that holds the length of the two numbers after it: the count
    /// of clusters, and the distance to the run before.
    /// </summary>
    public static void Decode(ReadOnlySpan<byte> list, long fileCluster, List<DataRun> runs)
    {
        long volumeCluster = 0;
        while (!list.IsEmpty && list[0] != 0)
        {
            var countLength = list[0] & 0x0F;
            var distanceLength = list[0] >> 4;
            if (countLength is 0 or > 8 || distanceLength > 8 || list.Length < 1 + countLength + distanceLength)
            {
                throw new NtfsFormatException("A run list is damaged.");
            }
            var count = ReadSigned(list.Slice(1, countLength));
            if (count <= 0) throw new NtfsFormatException("A run list is damaged.");

            if (distanceLength == 0)
            {
                runs.Add(new DataRun(fileCluster, -1, count));
            }
            else
            {
                volumeCluster += ReadSigned(list.Slice(1 + countLength, distanceLength));
                if (volumeCluster < 0) throw new NtfsFormatException("A run list is damaged.");
                runs.Add(new DataRun(fileCluster, volumeCluster, count));
            }
            fileCluster += count;
            list = list[(1 + countLength + distanceLength)..];
        }
    }

    /// <summary>A little-endian number of 1 to 8 bytes with a sign.</summary>
    private static long ReadSigned(ReadOnlySpan<byte> bytes)
    {
        long value = (sbyte)bytes[^1];
        for (var i = bytes.Length - 2; i >= 0; i--) value = (value << 8) | bytes[i];
        return value;
    }
}
