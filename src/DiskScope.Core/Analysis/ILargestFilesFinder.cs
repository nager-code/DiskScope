using DiskScope.Core.Model;

namespace DiskScope.Core.Analysis;

public interface ILargestFilesFinder
{
    /// <summary>The largest files, from large to small, as indexes into <see cref="FileSystemTree.Files"/>.</summary>
    IReadOnlyList<int> Find(FileSystemTree tree, LargestFilesQuery query);
}
