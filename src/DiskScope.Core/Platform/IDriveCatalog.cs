namespace DiskScope.Core.Platform;

/// <param name="Path">The root of the drive, such as C:\ or /home.</param>
/// <param name="Label">The name the drive was given; empty when it has none.</param>
public sealed record DriveSummary(string Path, string Label, string Format, long TotalSize, long FreeSize)
{
    public long UsedSize => TotalSize - FreeSize;
}

public interface IDriveCatalog
{
    /// <summary>The drives with files of the user on them, without virtual ones such as /proc.</summary>
    IReadOnlyList<DriveSummary> GetDrives();
}
