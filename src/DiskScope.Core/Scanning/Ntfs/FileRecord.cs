using System.Buffers.Binary;

namespace DiskScope.Core.Scanning.Ntfs;

/// <summary>
/// A record of the Master File Table. A file has one, and more ("extension records") when its attributes do not fit.
/// </summary>
internal readonly ref struct FileRecord
{
    private const uint Magic = 0x454C_4946; // "FILE"
    private const int HeaderLength = 0x30;

    // Every sector-sized piece of a record ends with a check value
    private const int FixupStride = 512;

    private readonly ReadOnlySpan<byte> _data;

    private FileRecord(ReadOnlySpan<byte> data) => _data = data;

    public bool IsInUse => (Flags & 1) != 0;

    public bool IsDirectory => (Flags & 2) != 0;

    /// <summary>Whether this record only holds further attributes of the file in <see cref="BaseRecord"/>.</summary>
    public bool IsExtension => BaseReference != 0;

    /// <summary>The first record of the file, for an extension record. It can be 0: the table itself.</summary>
    public long BaseRecord => ToRecordNumber(BaseReference);

    private ulong BaseReference => BinaryPrimitives.ReadUInt64LittleEndian(_data[0x20..]);

    private ushort Flags => BinaryPrimitives.ReadUInt16LittleEndian(_data[0x16..]);

    /// <summary>The attributes, to be used with foreach.</summary>
    public AttributeEnumerator GetEnumerator() => new(_data);

    /// <summary>A reference to a record: its number in 48 bits, and a counter of how often it was used again.</summary>
    public static long ToRecordNumber(ulong reference) => (long)(reference & 0xFFFF_FFFF_FFFF);

    /// <summary>Whether there is a record at all: those never used are empty.</summary>
    public static bool HasRecord(ReadOnlySpan<byte> data) => BinaryPrimitives.ReadUInt32LittleEndian(data) == Magic;

    /// <summary>
    /// Checks a record and puts back the bytes that NTFS replaced with check values. False when it was only
    /// written in part, as can happen while Windows is changing it.
    /// </summary>
    public static bool TryOpen(Span<byte> data, out FileRecord record)
    {
        record = default;
        if (!HasRecord(data)) return false;

        var arrayOffset = BinaryPrimitives.ReadUInt16LittleEndian(data[0x04..]);
        var arrayCount = BinaryPrimitives.ReadUInt16LittleEndian(data[0x06..]);
        if (arrayCount != data.Length / FixupStride + 1 || arrayOffset < 0x28 || arrayOffset + arrayCount * 2 > FixupStride - 2) return false;

        var array = data.Slice(arrayOffset, arrayCount * 2);
        for (var i = 1; i < arrayCount; i++)
        {
            var end = data.Slice(i * FixupStride - 2, 2);
            if (!end.SequenceEqual(array[..2])) return false;
            array.Slice(i * 2, 2).CopyTo(end);
        }
        record = new FileRecord(data);
        return true;
    }

    public ref struct AttributeEnumerator
    {
        private ReadOnlySpan<byte> _rest;

        public AttributeEnumerator(ReadOnlySpan<byte> record)
        {
            var first = BinaryPrimitives.ReadUInt16LittleEndian(record[0x14..]);
            _rest = first >= HeaderLength - 8 && first < record.Length ? record[first..] : default;
        }

        public FileAttribute Current { get; private set; }

        public bool MoveNext()
        {
            if (_rest.Length < FileAttribute.MinLength) return false;
            var type = (AttributeType)BinaryPrimitives.ReadUInt32LittleEndian(_rest);
            var length = BinaryPrimitives.ReadUInt32LittleEndian(_rest[4..]);
            if (type == AttributeType.End || length < FileAttribute.MinLength || length > _rest.Length) return false;
            Current = new FileAttribute(type, _rest[..(int)length]);
            _rest = _rest[(int)length..];
            return true;
        }
    }
}
