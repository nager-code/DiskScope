using System.Buffers.Binary;

namespace DiskScope.Core.Scanning.Ntfs;

/// <summary>An attribute of a file record: a name, the contents or other facts about a file.</summary>
internal readonly ref struct FileAttribute(AttributeType type, ReadOnlySpan<byte> data)
{
    public const int MinLength = 0x18;
    private const int NonResidentHeaderLength = 0x40;
    private const int CompressedHeaderLength = 0x48;
    private const ushort Compressed = 0x0001;
    private const ushort Sparse = 0x8000;

    private readonly ReadOnlySpan<byte> _data = data;

    public AttributeType Type { get; } = type;

    /// <summary>Whether the value lies outside the record, in clusters of its own.</summary>
    public bool IsNonResident => _data[8] != 0;

    /// <summary>Whether the attribute has a name. The contents of a file have none; alternate data streams do.</summary>
    public bool IsNamed => _data[9] != 0;

    /// <summary>The value of a resident attribute; empty when it is damaged.</summary>
    public ReadOnlySpan<byte> Value
    {
        get
        {
            if (IsNonResident) return default;
            var length = BinaryPrimitives.ReadUInt32LittleEndian(_data[0x10..]);
            var offset = BinaryPrimitives.ReadUInt16LittleEndian(_data[0x14..]);
            return offset + (long)length <= _data.Length ? _data.Slice(offset, (int)length) : default;
        }
    }

    /// <summary>
    /// The first cluster this part of a non-resident attribute describes. The contents of a very fragmented file are
    /// spread over several records, and only the part with cluster 0 knows the size.
    /// </summary>
    public long FirstCluster => HasNonResidentHeader ? BinaryPrimitives.ReadInt64LittleEndian(_data[0x10..]) : -1;

    /// <summary>The length of the value in bytes.</summary>
    public long Size => IsNonResident
        ? HasNonResidentHeader ? BinaryPrimitives.ReadInt64LittleEndian(_data[0x30..]) : 0
        : BinaryPrimitives.ReadUInt32LittleEndian(_data[0x10..]);

    /// <summary>
    /// The space the value takes on the volume, in bytes: whole clusters, without the ones that a compressed file
    /// saves and without holes. 0 for a resident attribute, which lies in the record itself.
    /// </summary>
    public long AllocatedSize
    {
        get
        {
            if (!HasNonResidentHeader) return 0;
            // Compressed and sparse attributes have a longer header, which also says what they really take
            var flags = BinaryPrimitives.ReadUInt16LittleEndian(_data[0x0C..]);
            return (flags & (Compressed | Sparse)) != 0 && _data.Length >= CompressedHeaderLength
                ? BinaryPrimitives.ReadInt64LittleEndian(_data[0x40..])
                : BinaryPrimitives.ReadInt64LittleEndian(_data[0x28..]);
        }
    }

    /// <summary>Adds the clusters of this part of a non-resident attribute.</summary>
    public void ReadRuns(List<DataRun> runs)
    {
        var offset = HasNonResidentHeader ? BinaryPrimitives.ReadUInt16LittleEndian(_data[0x20..]) : 0;
        if (offset < NonResidentHeaderLength || offset > _data.Length) throw new NtfsFormatException("An attribute is damaged.");
        DataRun.Decode(_data[offset..], FirstCluster, runs);
    }

    private bool HasNonResidentHeader => IsNonResident && _data.Length >= NonResidentHeaderLength;
}
