namespace DiskScope.Core.Analysis.Duplicates;

/// <summary>Files with the same contents.</summary>
/// <param name="FileSize">The size of each of them.</param>
/// <param name="Files">At least two, as indexes into <see cref="Model.FileSystemTree.Files"/>.</param>
public sealed record DuplicateGroup(long FileSize, IReadOnlyList<int> Files)
{
    /// <summary>The space that all copies but one take.</summary>
    public long WastedSize => FileSize * (Files.Count - 1);
}
