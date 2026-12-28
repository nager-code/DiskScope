using System.Buffers.Binary;

namespace DiskScope.Core.Scanning.Ntfs;

/// <summary>
/// The Master File Table: the file in which NTFS keeps a record for every file and folder. Knows where its pieces lie
/// on the volume and reads records by number. Used by several threads at the same time.
/// </summary>
internal sealed class MasterFileTable
{
    private const int AttributeListEntryLength = 0x1A;

    // NTFS allows 256 KB
    private const int MaxAttributeListLength = 1024 * 1024;

    private readonly IVolumeReader _volume;
    private readonly int _clusterSize;
    private readonly long _volumeSize;
    private readonly List<DataRun> _runs = [];

    private MasterFileTable(IVolumeReader volume, NtfsBootSector boot)
    {
        _volume = volume;
        _clusterSize = boot.ClusterSize;
        _volumeSize = boot.VolumeSize;
        RecordSize = boot.RecordSize;
    }

    public int RecordSize { get; }

    public long RecordCount { get; private set; }

    public static MasterFileTable Open(IVolumeReader volume)
    {
        var sector = new byte[NtfsBootSector.ReadLength];
        volume.ReadExactly(sector, 0);
        var boot = NtfsBootSector.Parse(sector);
        var table = new MasterFileTable(volume, boot);
        table.LocateRuns(boot.MftPosition);
        return table;
    }

    /// <summary>Reads records in a row into the buffer, whose length says how many.</summary>
    public void ReadRecords(long firstRecord, Span<byte> buffer)
    {
        ReadThrough(_volume, firstRecord * RecordSize, buffer);
    }

    internal void ReadThrough(IVolumeReader volume, long position, Span<byte> buffer)
    {
        while (!buffer.IsEmpty)
        {
            var run = FindRun(position / _clusterSize);
            var offsetInRun = position - run.FileCluster * _clusterSize;
            var length = (int)Math.Min(buffer.Length, run.Count * _clusterSize - offsetInRun);
            volume.ReadExactly(buffer[..length], run.VolumeCluster * _clusterSize + offsetInRun);
            buffer = buffer[length..];
            position += length;
        }
    }

    /// <summary>
    /// The table describes itself: its first record says where its pieces are. When it has many, that record only
    /// lists further records, which lie in the pieces known so far.
    /// </summary>
    private void LocateRuns(long position)
    {
        // Records can be smaller than the unit a drive is read in
        var buffer = new byte[Math.Max(RecordSize, NtfsBootSector.ReadLength)];
        _volume.ReadExactly(buffer, position);
        if (!FileRecord.TryOpen(buffer.AsSpan(0, RecordSize), out var record))
        {
            throw new NtfsFormatException("The Master File Table cannot be read.");
        }

        byte[]? attributeList = null;
        List<DataRun>? listRuns = null;
        foreach (var attribute in record)
        {
            if (attribute.Type == AttributeType.Data && !attribute.IsNamed && attribute.FirstCluster == 0)
            {
                attribute.ReadRuns(_runs);
                RecordCount = attribute.Size / RecordSize;
            }
            else if (attribute.Type == AttributeType.AttributeList)
            {
                if (attribute.IsNonResident)
                {
                    if (attribute.Size is < 0 or > MaxAttributeListLength) throw new NtfsFormatException("An attribute is damaged.");
                    attributeList = new byte[attribute.Size];
                    attribute.ReadRuns(listRuns = []);
                }
                else
                {
                    attributeList = attribute.Value.ToArray();
                }
            }
        }
        if (_runs.Count == 0 || RecordCount <= 0) throw new NtfsFormatException("The Master File Table cannot be read.");

        if (attributeList is not null)
        {
            if (listRuns is not null) ReadRuns(listRuns, attributeList);
            LocateFurtherRuns(attributeList);
        }

        // Each piece has to lie on the volume and follow the one before without a gap
        var volumeClusters = _volumeSize / _clusterSize;
        long next = 0;
        foreach (var run in _runs)
        {
            if (run.FileCluster != next || run.VolumeCluster < 0 || run.Count > volumeClusters - run.VolumeCluster)
            {
                throw new NtfsFormatException("Parts of the Master File Table are missing.");
            }
            next += run.Count;
        }
        if (RecordCount > next * _clusterSize / RecordSize) throw new NtfsFormatException("Parts of the Master File Table are missing.");
    }

    private void LocateFurtherRuns(ReadOnlySpan<byte> list)
    {
        var buffer = new byte[RecordSize];
        while (list.Length >= AttributeListEntryLength)
        {
            var type = (AttributeType)BinaryPrimitives.ReadUInt32LittleEndian(list);
            var length = BinaryPrimitives.ReadUInt16LittleEndian(list[4..]);
            var isNamed = list[6] != 0;
            var firstCluster = BinaryPrimitives.ReadInt64LittleEndian(list[8..]);
            var recordNumber = FileRecord.ToRecordNumber(BinaryPrimitives.ReadUInt64LittleEndian(list[0x10..]));
            if (length < AttributeListEntryLength || length > list.Length) return;
            list = list[length..];

            // The entries are in the order of the pieces; the first piece is known already
            if (type != AttributeType.Data || isNamed || firstCluster == 0) continue;

            ReadRecords(recordNumber, buffer);
            if (!FileRecord.TryOpen(buffer, out var record)) throw new NtfsFormatException("The Master File Table cannot be read.");
            foreach (var attribute in record)
            {
                if (attribute.Type == AttributeType.Data && !attribute.IsNamed && attribute.FirstCluster == firstCluster)
                {
                    attribute.ReadRuns(_runs);
                }
            }
        }
    }

    /// <summary>Reads the contents of a non-resident attribute.</summary>
    private void ReadRuns(List<DataRun> runs, Span<byte> target)
    {
        var cluster = new byte[_clusterSize];
        foreach (var run in runs)
        {
            if (run.VolumeCluster < 0) throw new NtfsFormatException("An attribute is damaged.");
            for (long i = 0; i < run.Count && !target.IsEmpty; i++)
            {
                _volume.ReadExactly(cluster, (run.VolumeCluster + i) * _clusterSize);
                var length = Math.Min(target.Length, cluster.Length);
                cluster.AsSpan(0, length).CopyTo(target);
                target = target[length..];
            }
        }
    }

    private DataRun FindRun(long cluster)
    {
        int low = 0, high = _runs.Count - 1;
        while (low <= high)
        {
            var middle = (low + high) / 2;
            var run = _runs[middle];
            if (cluster < run.FileCluster) high = middle - 1;
            else if (cluster >= run.FileCluster + run.Count) low = middle + 1;
            else return run;
        }
        throw new NtfsFormatException("Parts of the Master File Table are missing.");
    }
}
