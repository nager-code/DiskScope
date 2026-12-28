namespace DiskScope.Core.Scanning.Ntfs;

/// <summary>Finds the NTFS volume behind a path.</summary>
public interface INtfsVolumes
{
    /// <summary>Whether the path is the root of an NTFS volume whose raw contents the app may read.</summary>
    bool CanOpen(string path);

    /// <exception cref="IOException">The volume cannot be opened.</exception>
    IVolumeReader Open(string path);
}
