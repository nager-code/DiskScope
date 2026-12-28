using Microsoft.Win32.SafeHandles;

namespace DiskScope.Core.Analysis.Duplicates;

/// <summary>
/// Which file on which drive it is. Hard links are several names of one file: they have the same identity, and
/// deleting one of them would free nothing.
/// </summary>
public readonly record struct FileIdentity(ulong Volume, UInt128 File);

public interface IFileIdentityReader
{
    /// <summary>Null when the system or the drive has no such numbers.</summary>
    FileIdentity? Read(SafeFileHandle file);
}
