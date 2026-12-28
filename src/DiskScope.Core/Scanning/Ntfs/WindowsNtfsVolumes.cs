using DiskScope.Core.Platform;

namespace DiskScope.Core.Scanning.Ntfs;

/// <summary>The NTFS drives of this computer. Windows lets only administrators read them raw.</summary>
public sealed class WindowsNtfsVolumes : INtfsVolumes
{
    public bool CanOpen(string path) => Environment.IsPrivilegedProcess && IsNtfsDrive(path);

    /// <summary>Whether the path is the root of a local NTFS drive, such as C:\.</summary>
    public static bool IsNtfsDrive(string path)
    {
        if (!OperatingSystem.IsWindows() || !IsDriveRoot(path)) return false;
        try
        {
            var drive = new DriveInfo(path);
            return drive.DriveType is DriveType.Fixed or DriveType.Removable
                   && drive.IsReady
                   && drive.DriveFormat.Equals("NTFS", StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return false;
        }
    }

    public IVolumeReader Open(string path)
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException();
        return new HandleVolumeReader(Kernel32.OpenVolume($@"\\.\{path[0]}:"));
    }

    private static bool IsDriveRoot(string path) =>
        path.Length is 2 or 3 && char.IsAsciiLetter(path[0]) && path[1] == ':' && (path.Length == 2 || path[2] is '\\' or '/');
}
