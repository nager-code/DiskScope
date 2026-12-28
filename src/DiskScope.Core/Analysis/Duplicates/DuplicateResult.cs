namespace DiskScope.Core.Analysis.Duplicates;

/// <param name="Groups">From the most wasted space to the least.</param>
/// <param name="Unreadable">
/// The number of files that could have a duplicate but could not be read, or have changed since the scan.
/// </param>
public sealed record DuplicateResult(IReadOnlyList<DuplicateGroup> Groups, int Unreadable, TimeSpan Duration)
{
    public long WastedSize { get; } = Groups.Sum(g => g.WastedSize);

    /// <summary>The number of files in all groups.</summary>
    public int FileCount { get; } = Groups.Sum(g => g.Files.Count);
}
