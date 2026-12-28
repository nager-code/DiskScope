namespace DiskScope.Core.Scanning.Ntfs;

internal enum AttributeType : uint
{
    StandardInformation = 0x10,
    AttributeList = 0x20,
    FileName = 0x30,
    Data = 0x80,
    IndexAllocation = 0xA0,
    ReparsePoint = 0xC0,
    End = 0xFFFF_FFFF,
}
