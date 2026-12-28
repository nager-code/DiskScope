namespace DiskScope.Core.Platform;

/// <summary>What kind of drive a path is on, as far as it matters for reading many files.</summary>
public interface IDriveTraits
{
    /// <summary>
    /// Whether the drive has to move a head to get from one file to the next, as hard disks do. Reading several files
    /// at the same time makes such a drive slower, not faster. False when the system cannot tell.
    /// </summary>
    bool HasSeekPenalty(string path);
}
