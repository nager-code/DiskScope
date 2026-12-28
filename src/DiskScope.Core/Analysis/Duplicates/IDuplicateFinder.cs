using DiskScope.Core.Model;

namespace DiskScope.Core.Analysis.Duplicates;

public interface IDuplicateFinder
{
    /// <summary>Finds files with the same contents, in the background. Only reads; nothing is changed or deleted.</summary>
    /// <param name="minimumSize">Smaller files are ignored; empty files always are.</param>
    Task<DuplicateResult> FindAsync(FileSystemTree tree, long minimumSize, DuplicateProgress progress, CancellationToken cancellationToken);
}
