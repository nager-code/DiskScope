using System.Buffers.Binary;
using System.Text;
using DiskScope.Core.Scanning.Ntfs;

namespace DiskScope.Core.Tests;

internal enum AttributeListKind
{
    /// <summary>The first record describes the whole table.</summary>
    None,

    /// <summary>The table is in so many pieces that further records describe them; the first record lists those.</summary>
    Resident,

    /// <summary>The list itself does not fit into the first record either.</summary>
    NonResident,
}

/// <summary>
/// Writes the parts of an NTFS volume that the scanner reads, byte by byte, with whatever a test needs to be in them.
/// </summary>
internal sealed class NtfsVolumeBuilder(int clusterSize = 4096, int recordSize = 1024, int sectorSize = 512)
{
    public const int Root = 5;

    private const ushort InUse = 1;
    private const ushort Directory = 2;
    private const int RunsPerRecord = 8;
    private const int FirstTableRecord = 16;
    private const int FirstFreeRecord = 48;

    private static readonly DateTime Time = new(2024, 2, 29, 12, 34, 56, DateTimeKind.Utc);

    private readonly SortedDictionary<int, byte[]> _records = new()
    {
        [Root] = Record(recordSize, InUse | Directory, 0, StandardInformation(), FileName(Root, ".")),
    };

    public int AddFolder(int parent, string name) => Add(InUse | Directory, 0, StandardInformation(), FileName(parent, name));

    public int AddLink(int parent, string name, uint reparseTag) =>
        Add(InUse | Directory, 0, StandardInformation(FileAttributes.ReparsePoint), FileName(parent, name), ReparsePoint(reparseTag));

    public int AddFile(int parent, string name, long size, FileAttributes attributes = FileAttributes.Normal) =>
        Add(InUse, 0, StandardInformation(attributes), FileName(parent, name), Data(size));

    /// <summary>Adds a file with exactly these attributes, or further attributes of the file in <paramref name="baseRecord"/>.</summary>
    public int AddRecord(int baseRecord, params byte[][] attributes) => Add(InUse, baseRecord, attributes);

    public int AddDeleted(int parent, string name) => Add(0, 0, StandardInformation(), FileName(parent, name), Data(1));

    /// <summary>Turns a record added with <see cref="AddRecord"/> into a folder.</summary>
    public void MakeFolder(int record) => _records[record][0x16] |= (byte)Directory;

    /// <summary>Damages a record as if Windows had written only half of it.</summary>
    public void Tear(int record) => _records[record][510] ^= 0xFF;

    private int Add(int flags, int baseRecord, params byte[][] attributes)
    {
        var number = Math.Max(FirstFreeRecord, _records.Keys.Last() + 1);
        _records[number] = Record(recordSize, flags, baseRecord, attributes);
        return number;
    }

    // ---------------------------------------------------------- Attributes

    public static byte[] StandardInformation(FileAttributes attributes = FileAttributes.Normal)
    {
        var value = new byte[0x48];
        for (var i = 0; i < 4; i++) BinaryPrimitives.WriteInt64LittleEndian(value.AsSpan(i * 8), Time.ToFileTimeUtc());
        BinaryPrimitives.WriteInt32LittleEndian(value.AsSpan(0x20), (int)attributes);
        return Resident(0x10, value);
    }

    public static byte[] FileName(int parent, string name, byte nameSpace = 1)
    {
        var value = new byte[0x42 + name.Length * 2];
        BinaryPrimitives.WriteUInt64LittleEndian(value, Reference(parent));
        value[0x40] = (byte)name.Length;
        value[0x41] = nameSpace;
        Encoding.Unicode.GetBytes(name, value.AsSpan(0x42));
        return Resident(0x30, value);
    }

    /// <param name="allocated">The space on the volume; without it, the size in whole clusters of 4 KB.</param>
    /// <param name="compressed">
    /// What a compressed or sparse file really takes. Such a file says in <paramref name="allocated"/> what it would take otherwise.
    /// </param>
    public static byte[] Data(long size, long firstCluster = 0, long? allocated = null, long? compressed = null, string name = "") =>
        NonResident(0x80, size, firstCluster, [0x11, 0x01, 0x01], allocated ?? (size + 4095) / 4096 * 4096, compressed, name);

    /// <summary>The list of the entries of a folder that has too many for its record.</summary>
    public static byte[] IndexAllocation(long allocated) => NonResident(0xA0, allocated, 0, [0x11, 0x01, 0x01], allocated);

    public static byte[] ReparsePoint(uint tag) => Resident(0xC0, BitConverter.GetBytes((ulong)tag));

    /// <summary>The contents of a file that is small enough to lie in its record.</summary>
    public static byte[] ResidentData(int size) => Resident(0x80, new byte[size]);

    public static byte[] NamedStream(string name, int size)
    {
        var bytes = Encoding.Unicode.GetBytes(name);
        var attribute = Resident(0x80, new byte[size], bytes.Length);
        attribute[9] = (byte)name.Length;
        bytes.CopyTo(attribute, 0x18);
        return attribute;
    }

    private static byte[] Resident(uint type, ReadOnlySpan<byte> value, int nameLength = 0)
    {
        var offset = Align(0x18 + nameLength);
        var attribute = new byte[Align(offset + value.Length)];
        BinaryPrimitives.WriteUInt32LittleEndian(attribute, type);
        BinaryPrimitives.WriteInt32LittleEndian(attribute.AsSpan(4), attribute.Length);
        BinaryPrimitives.WriteInt32LittleEndian(attribute.AsSpan(0x10), value.Length);
        BinaryPrimitives.WriteInt16LittleEndian(attribute.AsSpan(0x14), (short)offset);
        value.CopyTo(attribute.AsSpan(offset));
        return attribute;
    }

    private static byte[] NonResident(uint type, long size, long firstCluster, ReadOnlySpan<byte> runs, long allocated = 0, long? compressed = null, string name = "")
    {
        // The name comes after the header, which is longer for compressed and sparse attributes, and the runs after the name
        var header = compressed is null ? 0x40 : 0x48;
        var runOffset = Align(header + name.Length * 2);
        var attribute = new byte[Align(runOffset + runs.Length + 1)];
        BinaryPrimitives.WriteUInt32LittleEndian(attribute, type);
        BinaryPrimitives.WriteInt32LittleEndian(attribute.AsSpan(4), attribute.Length);
        attribute[8] = 1;
        attribute[9] = (byte)name.Length;
        BinaryPrimitives.WriteInt16LittleEndian(attribute.AsSpan(0x0A), (short)header);
        if (compressed is not null) BinaryPrimitives.WriteUInt16LittleEndian(attribute.AsSpan(0x0C), 0x8000);
        BinaryPrimitives.WriteInt64LittleEndian(attribute.AsSpan(0x10), firstCluster);
        BinaryPrimitives.WriteInt16LittleEndian(attribute.AsSpan(0x20), (short)runOffset);
        // Only the first part of a file knows its sizes
        BinaryPrimitives.WriteInt64LittleEndian(attribute.AsSpan(0x28), firstCluster == 0 ? allocated : 0x7777);
        BinaryPrimitives.WriteInt64LittleEndian(attribute.AsSpan(0x30), firstCluster == 0 ? size : 0x7777);
        if (compressed is { } taken) BinaryPrimitives.WriteInt64LittleEndian(attribute.AsSpan(0x40), taken);
        Encoding.Unicode.GetBytes(name, attribute.AsSpan(header));
        runs.CopyTo(attribute.AsSpan(runOffset));
        return attribute;
    }

    // ------------------------------------------------------------- Records

    private static byte[] Record(int size, int flags, int baseRecord, params byte[][] attributes)
    {
        const int fixups = 0x30;
        var fixupCount = size / 512 + 1;
        var record = new byte[size];
        "FILE"u8.CopyTo(record);
        BinaryPrimitives.WriteInt16LittleEndian(record.AsSpan(0x04), fixups);
        BinaryPrimitives.WriteInt16LittleEndian(record.AsSpan(0x06), (short)fixupCount);
        var position = Align(fixups + fixupCount * 2);
        BinaryPrimitives.WriteInt16LittleEndian(record.AsSpan(0x14), (short)position);
        BinaryPrimitives.WriteInt16LittleEndian(record.AsSpan(0x16), (short)flags);
        if (baseRecord != 0) BinaryPrimitives.WriteUInt64LittleEndian(record.AsSpan(0x20), Reference(baseRecord));

        foreach (var attribute in attributes)
        {
            attribute.CopyTo(record, position);
            position += attribute.Length;
        }
        BinaryPrimitives.WriteUInt32LittleEndian(record.AsSpan(position), 0xFFFF_FFFF);

        // The last two bytes of each 512 move to the start, and a check value takes their place
        BinaryPrimitives.WriteInt16LittleEndian(record.AsSpan(fixups), 0x1234);
        for (var i = 1; i < fixupCount; i++)
        {
            var end = record.AsSpan(i * 512 - 2, 2);
            end.CopyTo(record.AsSpan(fixups + i * 2));
            BinaryPrimitives.WriteInt16LittleEndian(end, 0x1234);
        }
        return record;
    }

    private static ulong Reference(int record) => (uint)record + (3UL << 48);

    private static int Align(int length) => (length + 7) & ~7;

    // -------------------------------------------------------------- Volume

    /// <summary>Puts the volume together.</summary>
    /// <param name="recordsPerPiece">
    /// The Master File Table is cut into pieces of this many records, which lie on the volume in reverse order with
    /// gaps in between. The first piece is always large enough for the records that describe the table.
    /// </param>
    public byte[] Build(int recordsPerPiece = int.MaxValue, AttributeListKind attributeList = AttributeListKind.None)
    {
        var recordCount = _records.Keys.Last() + 1;
        var tableClusters = (int)(((long)recordCount * recordSize + clusterSize - 1) / clusterSize);
        var firstPiece = Math.Min(tableClusters, Math.Max(1, FirstFreeRecord * recordSize / clusterSize));
        var otherPieces = (int)Math.Clamp((long)recordsPerPiece * recordSize / clusterSize, 1, tableClusters);

        var lengths = new List<int> { firstPiece };
        for (var rest = tableClusters - firstPiece; rest > 0; rest -= lengths[^1]) lengths.Add(Math.Min(rest, otherPieces));

        // From the end of the volume to the start; the boot sector takes the first clusters, the attribute list the next
        var listCluster = Math.Max(1, 4096 / clusterSize);
        var listClusters = Math.Max(1, 4096 / clusterSize);
        var volumeClusters = listCluster + listClusters + lengths.Sum(l => l + 1);
        var pieces = new List<(int FileCluster, int VolumeCluster, int Count)>();
        for (int fileCluster = 0, end = volumeClusters, i = 0; i < lengths.Count; fileCluster += lengths[i++])
        {
            pieces.Add((fileCluster, end -= lengths[i], lengths[i]));
            end--;
        }

        DescribeTable(pieces, (long)recordCount * recordSize, attributeList, listCluster, out var list);

        var volume = new byte[(long)volumeClusters * clusterSize];
        WriteBootSector(volume, pieces[0].VolumeCluster);
        list.CopyTo(volume.AsSpan(listCluster * clusterSize));
        foreach (var (number, record) in _records)
        {
            for (var i = 0; i < recordSize; i++)
            {
                var position = number * recordSize + i;
                var piece = pieces.FindLast(p => p.FileCluster <= position / clusterSize);
                volume[(piece.VolumeCluster - piece.FileCluster) * clusterSize + position] = record[i];
            }
        }
        return volume;
    }

    private void DescribeTable(List<(int FileCluster, int VolumeCluster, int Count)> pieces, long size, AttributeListKind kind, int listCluster, out byte[] list)
    {
        list = [];
        if (kind == AttributeListKind.None)
        {
            _records[0] = Record(recordSize, InUse, 0, StandardInformation(), FileName(Root, "$MFT"), NonResident(0x80, size, 0, Runs(pieces)));
            return;
        }

        var parts = pieces.Chunk(RunsPerRecord).ToList();
        Assert.InRange(parts.Count, 2, FirstFreeRecord - FirstTableRecord);
        for (var i = 1; i < parts.Count; i++)
        {
            _records[FirstTableRecord + i - 1] = ExtensionOfTable(NonResident(0x80, size, parts[i][0].FileCluster, Runs(parts[i])));
        }

        using var entries = new MemoryStream();
        for (var i = 0; i < parts.Count; i++)
        {
            var entry = new byte[0x20];
            BinaryPrimitives.WriteUInt32LittleEndian(entry, 0x80);
            BinaryPrimitives.WriteInt16LittleEndian(entry.AsSpan(4), 0x20);
            BinaryPrimitives.WriteInt64LittleEndian(entry.AsSpan(8), parts[i][0].FileCluster);
            BinaryPrimitives.WriteUInt64LittleEndian(entry.AsSpan(0x10), Reference(i == 0 ? 0 : FirstTableRecord + i - 1));
            entries.Write(entry);
        }
        list = entries.ToArray();

        var listAttribute = kind == AttributeListKind.Resident
            ? Resident(0x20, list)
            : NonResident(0x20, list.Length, 0, Runs([(0, listCluster, Math.Max(1, 4096 / clusterSize))]));
        _records[0] = Record(recordSize, InUse, 0, StandardInformation(), listAttribute, FileName(Root, "$MFT"), NonResident(0x80, size, 0, Runs(parts[0])));
        if (kind == AttributeListKind.Resident) list = [];
    }

    /// <summary>A record that extends record 0, whose reference is not 0 only because of the counter in it.</summary>
    private byte[] ExtensionOfTable(byte[] attribute)
    {
        var record = Record(recordSize, InUse, 0, attribute);
        BinaryPrimitives.WriteUInt64LittleEndian(record.AsSpan(0x20), Reference(0));
        return record;
    }

    private static byte[] Runs(IEnumerable<(int FileCluster, int VolumeCluster, int Count)> pieces)
    {
        using var runs = new MemoryStream();
        var before = 0;
        foreach (var (_, volumeCluster, count) in pieces)
        {
            var numbers = new byte[7];
            numbers[0] = 0x33;
            Write24(numbers.AsSpan(1), count);
            Write24(numbers.AsSpan(4), volumeCluster - before);
            runs.Write(numbers);
            before = volumeCluster;
        }
        return runs.ToArray();

        static void Write24(Span<byte> target, int value)
        {
            for (var i = 0; i < 3; i++) target[i] = (byte)(value >> (8 * i));
        }
    }

    private void WriteBootSector(Span<byte> volume, long tableCluster)
    {
        "NTFS    "u8.CopyTo(volume[3..]);
        BinaryPrimitives.WriteInt16LittleEndian(volume[0x0B..], (short)sectorSize);
        // As Windows writes it: up to 128 sectors their count, above that the negative power of two of the count
        volume[0x0D] = clusterSize / sectorSize <= 0x80 ? (byte)(clusterSize / sectorSize) : (byte)-int.Log2(clusterSize / sectorSize);
        BinaryPrimitives.WriteInt64LittleEndian(volume[0x28..], volume.Length / sectorSize);
        BinaryPrimitives.WriteInt64LittleEndian(volume[0x30..], tableCluster);
        volume[0x40] = recordSize >= clusterSize ? (byte)(recordSize / clusterSize) : (byte)-int.Log2(recordSize);
    }
}

/// <summary>Volumes in memory. Checks that they are read as a real one has to be: in whole sectors.</summary>
internal sealed class MemoryVolumes(byte[] volume, int sectorSize = 512) : INtfsVolumes, IVolumeReader
{
    public bool CanOpen(string path) => true;

    public IVolumeReader Open(string path) => this;

    public void ReadExactly(Span<byte> buffer, long position)
    {
        if (position % sectorSize != 0 || buffer.Length % sectorSize != 0) throw new InvalidOperationException("Not in whole sectors.");
        if (position < 0 || position + buffer.Length > volume.Length) throw new EndOfStreamException();
        volume.AsSpan((int)position, buffer.Length).CopyTo(buffer);
    }

    public void Dispose()
    {
    }
}
