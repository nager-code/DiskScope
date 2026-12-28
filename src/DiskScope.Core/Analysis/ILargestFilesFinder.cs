using DiskScope.Core.Model;

namespace DiskScope.Core.Analysis;

public interface ILargestFilesFinder
{
    /// <summary>
    /// The files that take the most space on the drive (<see cref="FileEntry.SizeOnDrive"/>), from large to small, as
    /// indexes into <see cref="FileSystemTree.Files"/>.
    /// </summary>
    /// <exception cref="OperationCanceledException">The answer is no longer needed.</exception>
    IReadOnlyList<int> Find(FileSystemTree tree, LargestFilesQuery query, CancellationToken cancellationToken = default);
}
