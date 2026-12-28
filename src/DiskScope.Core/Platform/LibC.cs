using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Win32.SafeHandles;

namespace DiskScope.Core.Platform;

/// <summary>The one function of Linux that .NET does not offer.</summary>
internal static partial class LibC
{
    private const int EmptyPath = 0x1000;
    private const uint WantInode = 0x100;

    /// <summary>The device and the number of a file on it: the same for all hard links to one file.</summary>
    [SupportedOSPlatform("linux")]
    public static unsafe (ulong Device, ulong Inode)? GetFileId(SafeFileHandle handle)
    {
        try
        {
            StatX result;
            return statx(handle, "", EmptyPath, WantInode, &result) == 0
                ? (((ulong)result.DeviceMajor << 32) | result.DeviceMinor, result.Inode)
                : null;
        }
        catch (EntryPointNotFoundException)
        {
            return null; // A C library from before 2018
        }
    }

    [LibraryImport("libc", StringMarshalling = StringMarshalling.Utf8)]
    private static unsafe partial int statx(SafeFileHandle directory, string path, int flags, uint mask, StatX* result);

    /// <summary>struct statx of the kernel, which has the same layout on every processor.</summary>
    [StructLayout(LayoutKind.Explicit, Size = 256)]
    private struct StatX
    {
        [FieldOffset(32)] public ulong Inode;
        [FieldOffset(136)] public uint DeviceMajor;
        [FieldOffset(140)] public uint DeviceMinor;
    }
}
