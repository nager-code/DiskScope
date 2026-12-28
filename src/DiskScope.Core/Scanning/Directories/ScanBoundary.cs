using DiskScope.Core.Platform;

namespace DiskScope.Core.Scanning.Directories;

public sealed class ScanBoundary : IScanBoundary
{
    /// <summary>
    /// On Linux and macOS, other drives and the virtual file systems (/proc, /sys) are mounted into the tree. On
    /// Windows a drive in a folder is a reparse point, see <see cref="IsLink"/>.
    /// </summary>
    public IReadOnlySet<string> GetForeignFolders(string root)
    {
        if (OperatingSystem.IsWindows()) return new HashSet<string>();
        try
        {
            return DriveInfo.GetDrives()
                .Select(d => Path.TrimEndingDirectorySeparator(d.Name))
                .Where(d => d != Path.TrimEndingDirectorySeparator(root))
                .ToHashSet(StringComparer.Ordinal);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new HashSet<string>();
        }
    }

    public bool IsLink(string folder)
    {
        if (!OperatingSystem.IsWindows()) return true; // Only symbolic links are reported as reparse points
        // OneDrive folders are reparse points as well, but no links. When in doubt, the folder is not entered.
        return Kernel32.GetReparseTag(folder) is not { } tag || Kernel32.IsNameSurrogate(tag);
    }
}
