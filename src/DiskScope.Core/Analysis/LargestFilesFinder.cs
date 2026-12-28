using System.IO.Enumeration;
using DiskScope.Core.Model;

namespace DiskScope.Core.Analysis;

public sealed class LargestFilesFinder : ILargestFilesFinder
{
    // Often enough to stop within a few milliseconds, seldom enough not to slow the search down
    private const int FilesPerCancellationCheck = 1 << 16;

    public IReadOnlyList<int> Find(FileSystemTree tree, LargestFilesQuery query, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(query.Count);
        if (query.Count == 0) return [];

        var folders = query.Folder == FileSystemTree.Root ? null : FoldersBelow(tree, query.Folder);
        var pattern = query.NamePattern.Trim();
        var isWildcard = pattern.AsSpan().ContainsAny('*', '?');
        var files = tree.Files;

        // The smallest of the files kept so far is on top: a file has to be larger than it to get in
        var kept = new PriorityQueue<int, (long Size, int Order)>();
        for (var i = 0; i < files.Length; i++)
        {
            if (i % FilesPerCancellationCheck == 0) cancellationToken.ThrowIfCancellationRequested();
            ref readonly var file = ref files[i];
            var priority = (file.SizeOnDrive, -i);
            if (kept.Count == query.Count && kept.TryPeek(out _, out var smallest) && priority.CompareTo(smallest) <= 0) continue;
            if (folders is not null && !folders[file.Folder]) continue;
            if (pattern.Length > 0 && !Matches(tree.GetFileNameSpan(i), pattern, isWildcard)) continue;

            if (kept.Count == query.Count) kept.DequeueEnqueue(i, priority);
            else kept.Enqueue(i, priority);
        }

        var result = new int[kept.Count];
        for (var i = result.Length - 1; i >= 0; i--) result[i] = kept.Dequeue();
        return result;
    }

    private static bool Matches(ReadOnlySpan<char> name, string pattern, bool isWildcard) => isWildcard
        ? FileSystemName.MatchesSimpleExpression(pattern, name)
        : name.Contains(pattern, StringComparison.OrdinalIgnoreCase);

    /// <summary>For each folder, whether it is the given one or lies below it.</summary>
    private static bool[] FoldersBelow(FileSystemTree tree, int folder)
    {
        var folders = tree.Folders;
        var below = new bool[folders.Length];
        below[folder] = true;
        // A folder comes after the one it is in, so one pass is enough
        for (var i = folder + 1; i < folders.Length; i++) below[i] = below[folders[i].Parent];
        return below;
    }
}
