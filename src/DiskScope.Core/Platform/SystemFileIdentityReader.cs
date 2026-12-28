using DiskScope.Core.Analysis.Duplicates;
using Microsoft.Win32.SafeHandles;

namespace DiskScope.Core.Platform;

/// <summary>Asks Windows or Linux which file an open file is.</summary>
public sealed class SystemFileIdentityReader : IFileIdentityReader
{
    public FileIdentity? Read(SafeFileHandle file)
    {
        if (OperatingSystem.IsWindows()) return Kernel32.GetFileId(file) is { } id ? new FileIdentity(id.Volume, id.File) : null;
        if (OperatingSystem.IsLinux()) return LibC.GetFileId(file) is { } id ? new FileIdentity(id.Device, id.Inode) : null;
        return null;
    }
}
