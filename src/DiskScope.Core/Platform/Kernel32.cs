using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Win32.SafeHandles;

namespace DiskScope.Core.Platform;

/// <summary>The few functions of Windows that .NET does not offer.</summary>
internal static partial class Kernel32
{
    private const uint GenericRead = 0x8000_0000;
    private const uint FileReadAttributes = 0x80;
    private const uint ShareAll = 0x1 | 0x2 | 0x4;
    private const uint OpenExisting = 3;
    private const uint FlagBackupSemantics = 0x0200_0000;
    private const uint FlagOpenReparsePoint = 0x0020_0000;

    private const uint StorageQueryProperty = 0x002D_1400;
    private const uint SeekPenaltyProperty = 7;

    private const int FileAttributeTagInfoClass = 9;
    private const int FileIdInfoClass = 18;

    /// <summary>Opens a volume such as \\.\C: for reading its raw contents. Needs administrator rights.</summary>
    [SupportedOSPlatform("windows")]
    public static SafeFileHandle OpenVolume(string device)
    {
        var handle = CreateFile(device, GenericRead, ShareAll, IntPtr.Zero, OpenExisting, 0, IntPtr.Zero);
        if (!handle.IsInvalid) return handle;
        var error = Marshal.GetLastPInvokeError();
        handle.Dispose();
        throw new IOException($"{device} cannot be opened (error {error}).");
    }

    /// <summary>What kind of reparse point a folder is; null when it cannot be opened.</summary>
    [SupportedOSPlatform("windows")]
    public static unsafe uint? GetReparseTag(string folder)
    {
        using var handle = CreateFile(ToExtendedPath(folder), FileReadAttributes, ShareAll, IntPtr.Zero, OpenExisting,
            FlagBackupSemantics | FlagOpenReparsePoint, IntPtr.Zero);
        if (handle.IsInvalid) return null;
        FileAttributeTagInfo info;
        return GetFileInformationByHandleEx(handle, FileAttributeTagInfoClass, &info, (uint)sizeof(FileAttributeTagInfo))
            ? info.ReparseTag
            : null;
    }

    /// <summary>Whether a reparse point stands for another file or folder: symbolic links, junctions, mounted drives.</summary>
    public static bool IsNameSurrogate(uint reparseTag) => (reparseTag & 0x2000_0000) != 0;

    /// <summary>
    /// Whether a reparse point marks a file or folder of a cloud provider such as OneDrive. Files that are on the
    /// drive have it as well as those that are only in the cloud.
    /// </summary>
    public static bool IsCloudTag(uint reparseTag) => (reparseTag & 0xFFFF_0FFF) == 0x9000_001A;

    /// <summary>The volume and the number of a file on it: the same for all hard links to one file.</summary>
    [SupportedOSPlatform("windows")]
    public static unsafe (ulong Volume, UInt128 File)? GetFileId(SafeFileHandle handle)
    {
        FileIdInfo info;
        return GetFileInformationByHandleEx(handle, FileIdInfoClass, &info, (uint)sizeof(FileIdInfo))
            ? (info.VolumeSerialNumber, new UInt128(info.FileIdHigh, info.FileIdLow))
            : null;
    }

    /// <summary>
    /// Whether a volume such as \\.\C: is on a drive that has to move a head to reach a file; null when the drive does
    /// not say. Needs no special rights.
    /// </summary>
    [SupportedOSPlatform("windows")]
    public static unsafe bool? HasSeekPenalty(string device)
    {
        using var handle = CreateFile(device, 0, ShareAll, IntPtr.Zero, OpenExisting, 0, IntPtr.Zero);
        if (handle.IsInvalid) return null;
        var query = new StoragePropertyQuery { PropertyId = SeekPenaltyProperty };
        SeekPenaltyDescriptor answer = default;
        return DeviceIoControl(handle, StorageQueryProperty, &query, (uint)sizeof(StoragePropertyQuery), &answer, (uint)sizeof(SeekPenaltyDescriptor), out var length, IntPtr.Zero)
               && length >= sizeof(SeekPenaltyDescriptor)
            ? answer.IncursSeekPenalty != 0
            : null;
    }

    /// <summary>The form of a path that may be longer than 260 characters.</summary>
    internal static string ToExtendedPath(string path)
    {
        if (path.StartsWith(@"\\?\", StringComparison.Ordinal) || path.StartsWith(@"\\.\", StringComparison.Ordinal)) return path;
        return path.StartsWith(@"\\", StringComparison.Ordinal) ? @"\\?\UNC\" + path[2..] : @"\\?\" + path;
    }

    [LibraryImport("kernel32.dll", EntryPoint = "CreateFileW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    private static partial SafeFileHandle CreateFile(string fileName, uint desiredAccess, uint shareMode, IntPtr securityAttributes,
        uint creationDisposition, uint flagsAndAttributes, IntPtr templateFile);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static unsafe partial bool GetFileInformationByHandleEx(SafeFileHandle file, int infoClass, void* info, uint size);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static unsafe partial bool DeviceIoControl(SafeFileHandle device, uint code, void* input, uint inputLength, void* output, uint outputLength,
        out uint returned, IntPtr overlapped);

    [StructLayout(LayoutKind.Sequential)]
    private struct StoragePropertyQuery
    {
        public uint PropertyId;
        public uint QueryType;
        public uint AdditionalParameters;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SeekPenaltyDescriptor
    {
        public uint Version;
        public uint Size;
        public byte IncursSeekPenalty;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FileAttributeTagInfo
    {
        public uint FileAttributes;
        public uint ReparseTag;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FileIdInfo
    {
        public ulong VolumeSerialNumber;
        public ulong FileIdLow;
        public ulong FileIdHigh;
    }
}
