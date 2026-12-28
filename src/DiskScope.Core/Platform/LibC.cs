using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Win32.SafeHandles;

namespace DiskScope.Core.Platform;

/// <summary>What Linux knows about a file, as far as a scan needs it.</summary>
/// <param name="Device">The file system the file is on.</param>
/// <param name="Inode">The number of the file on it: the same for all hard links to one file.</param>
/// <param name="Links">The number of names the file has.</param>
/// <param name="SizeOnDrive">The space it takes: whole blocks, without holes.</param>
internal readonly record struct LinuxFileStatus(
    LinuxFileKind Kind, ulong Device, ulong Inode, uint Links, long Size, long SizeOnDrive, long LastWriteTicks);

internal enum LinuxFileKind
{
    /// <summary>A device, pipe or socket.</summary>
    Other,
    File,
    Folder,
    SymbolicLink,
}

/// <summary>The one function of Linux that .NET does not offer.</summary>
internal static partial class LibC
{
    private const int CurrentFolder = -100;
    private const int DoNotFollowLinks = 0x100;
    private const int DoNotMount = 0x800;
    private const int EmptyPath = 0x1000;
    private const uint WantInode = 0x100;
    private const uint WantBasics = 0x7FF;

    private const int KindMask = 0xF000;
    private const int KindFile = 0x8000;
    private const int KindFolder = 0x4000;
    private const int KindSymbolicLink = 0xA000;

    private static readonly long UnixEpochTicks = DateTime.UnixEpoch.Ticks;
    private static readonly long MaxSeconds = (DateTime.MaxValue.Ticks - DateTime.UnixEpoch.Ticks) / TimeSpan.TicksPerSecond - 1;

    /// <summary>Whether <see cref="TryGetStatus"/> works here: on Linux with a C library from 2018 or later.</summary>
    public static bool HasStatus { get; } = OperatingSystem.IsLinux() && Probe();

    /// <summary>The device and the number of a file on it: the same for all hard links to one file.</summary>
    [SupportedOSPlatform("linux")]
    public static unsafe (ulong Device, ulong Inode)? GetFileId(SafeFileHandle handle)
    {
        try
        {
            StatX result;
            return statx(handle, "", EmptyPath, WantInode, &result) == 0 ? (DeviceOf(result), result.Inode) : null;
        }
        catch (EntryPointNotFoundException)
        {
            return null; // A C library from before 2018
        }
    }

    /// <summary>
    /// Asks for a file, folder or link itself (a link is not followed) in one call, without creating a string.
    /// </summary>
    /// <param name="path">The full path as UTF-8, with a 0 at the end.</param>
    [SupportedOSPlatform("linux")]
    public static unsafe bool TryGetStatus(ReadOnlySpan<byte> path, out LinuxFileStatus status)
    {
        StatX result;
        fixed (byte* start = path)
        {
            if (statx(CurrentFolder, start, DoNotFollowLinks | DoNotMount, WantBasics, &result) != 0 || (result.Mask & WantBasics) != WantBasics)
            {
                status = default;
                return false;
            }
        }

        var kind = (result.Mode & KindMask) switch
        {
            KindFile => LinuxFileKind.File,
            KindFolder => LinuxFileKind.Folder,
            KindSymbolicLink => LinuxFileKind.SymbolicLink,
            _ => LinuxFileKind.Other,
        };
        var ticks = result.ModifiedSeconds > -UnixEpochTicks / TimeSpan.TicksPerSecond && result.ModifiedSeconds < MaxSeconds
            ? UnixEpochTicks + result.ModifiedSeconds * TimeSpan.TicksPerSecond + result.ModifiedNanoseconds / 100
            : 0;
        // Blocks are counted in units of 512 bytes, whatever the block size of the file system is
        var blocks = (long)Math.Min(result.Blocks, long.MaxValue / 512);
        status = new LinuxFileStatus(kind, DeviceOf(result), result.Inode, result.Links, (long)Math.Min(result.Size, long.MaxValue), blocks * 512, ticks);
        return true;
    }

    private static bool Probe()
    {
        try
        {
            return OperatingSystem.IsLinux() && TryGetStatus("/\0"u8, out _);
        }
        catch (Exception ex) when (ex is EntryPointNotFoundException or DllNotFoundException)
        {
            return false;
        }
    }

    private static ulong DeviceOf(in StatX status) => ((ulong)status.DeviceMajor << 32) | status.DeviceMinor;

    [LibraryImport("libc", StringMarshalling = StringMarshalling.Utf8)]
    private static unsafe partial int statx(SafeFileHandle directory, string path, int flags, uint mask, StatX* result);

    [LibraryImport("libc")]
    private static unsafe partial int statx(int directory, byte* path, int flags, uint mask, StatX* result);

    /// <summary>struct statx of the kernel, which has the same layout on every processor.</summary>
    [StructLayout(LayoutKind.Explicit, Size = 256)]
    private struct StatX
    {
        [FieldOffset(0)] public uint Mask;
        [FieldOffset(16)] public uint Links;
        [FieldOffset(28)] public ushort Mode;
        [FieldOffset(32)] public ulong Inode;
        [FieldOffset(40)] public ulong Size;
        [FieldOffset(48)] public ulong Blocks;
        [FieldOffset(112)] public long ModifiedSeconds;
        [FieldOffset(120)] public uint ModifiedNanoseconds;
        [FieldOffset(136)] public uint DeviceMajor;
        [FieldOffset(140)] public uint DeviceMinor;
    }
}
