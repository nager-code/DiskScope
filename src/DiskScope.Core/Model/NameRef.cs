namespace DiskScope.Core.Model;

/// <summary>Where a name lies in the <see cref="NameStore"/>.</summary>
public readonly struct NameRef
{
    internal NameRef(uint offset, ushort length)
    {
        Offset = offset;
        Length = length;
    }

    internal uint Offset { get; }

    internal ushort Length { get; }
}
