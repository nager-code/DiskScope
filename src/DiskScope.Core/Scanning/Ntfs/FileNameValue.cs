using System.Buffers.Binary;
using System.Runtime.InteropServices;

namespace DiskScope.Core.Scanning.Ntfs;

/// <summary>A name of a file and the folder it has it in. A file with hard links has several.</summary>
internal readonly ref struct FileNameValue
{
    private const int HeaderLength = 0x42;
    private const byte DosNamespace = 2;

    private readonly ReadOnlySpan<byte> _data;

    private FileNameValue(ReadOnlySpan<byte> data) => _data = data;

    public long ParentRecord => FileRecord.ToRecordNumber(BinaryPrimitives.ReadUInt64LittleEndian(_data));

    /// <summary>Whether this is only the short 8.3 form (PROGRA~1) of another name.</summary>
    public bool IsShortForm => _data[0x41] == DosNamespace;

    // NTFS and every platform .NET runs on store characters as little-endian UTF-16
    public ReadOnlySpan<char> Name => MemoryMarshal.Cast<byte, char>(_data.Slice(HeaderLength, _data[0x40] * 2));

    public static bool TryParse(ReadOnlySpan<byte> value, out FileNameValue name)
    {
        name = new FileNameValue(value);
        return value.Length > HeaderLength && value[0x40] > 0 && value.Length >= HeaderLength + value[0x40] * 2;
    }
}
