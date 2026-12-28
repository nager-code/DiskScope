namespace DiskScope.Core.Platform;

public sealed class DriveCatalog : IDriveCatalog
{
    // On Linux these are mounted as drives too, but hold nothing one could clean up
    private static readonly string[] SystemFolders = ["/proc", "/sys", "/dev", "/run", "/boot", "/snap", "/etc", "/var/lib/docker"];
    private static readonly string[] VirtualFormats = ["tmpfs", "overlay", "squashfs", "fuse.portal", "nsfs", "efivarfs"];

    public IReadOnlyList<DriveSummary> GetDrives()
    {
        try
        {
            return DriveInfo.GetDrives().Select(Read).OfType<DriveSummary>().ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    /// <summary>Null when the drive is empty, not reachable or none of the user's.</summary>
    private static DriveSummary? Read(DriveInfo drive)
    {
        try
        {
            if (!OperatingSystem.IsWindows() && drive.Name != "/" && IsSystemMount(drive)) return null;
            if (drive.DriveType is DriveType.CDRom or DriveType.NoRootDirectory || !drive.IsReady || drive.TotalSize <= 0) return null;
            var label = OperatingSystem.IsWindows() ? drive.VolumeLabel : string.Empty;
            return new DriveSummary(drive.Name, label, drive.DriveFormat, drive.TotalSize, drive.TotalFreeSpace);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static bool IsSystemMount(DriveInfo drive) =>
        SystemFolders.Any(f => drive.Name == f || drive.Name.StartsWith(f + "/", StringComparison.Ordinal))
        || VirtualFormats.Contains(drive.DriveFormat)
        || File.Exists(drive.Name); // A single file mounted into a container
}
