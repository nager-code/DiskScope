using DiskScope.Core.Model;

namespace DiskScope.Core.Analysis;

public sealed class FolderSorter : IFolderSorter
{
    public int[] GetSubfolders(FileSystemTree tree, int folder, FolderSort sort, bool descending)
    {
        ref readonly var parent = ref tree.Folders[folder];
        var result = new int[parent.FolderCount];
        for (var i = 0; i < result.Length; i++) result[i] = parent.FirstFolder + i;

        Comparison<int> compareNames = (a, b) =>
            tree.GetFolderNameSpan(a).CompareTo(tree.GetFolderNameSpan(b), StringComparison.OrdinalIgnoreCase);
        if (sort == FolderSort.Name)
        {
            Array.Sort(result, descending ? (a, b) => compareNames(b, a) : compareNames);
            return result;
        }

        var sign = descending ? -1 : 1;
        Array.Sort(result, (a, b) =>
        {
            var order = GetValue(tree.Folders[a], sort).CompareTo(GetValue(tree.Folders[b], sort)) * sign;
            return order != 0 ? order : compareNames(a, b);
        });
        return result;
    }

    private static long GetValue(in FolderEntry folder, FolderSort sort) => sort switch
    {
        FolderSort.Size => folder.TotalSize,
        FolderSort.Files => folder.TotalFiles,
        FolderSort.DirectFiles => folder.FileCount,
        FolderSort.Folders => folder.TotalFolders,
        FolderSort.Modified => folder.LastWriteTicks,
        _ => throw new ArgumentOutOfRangeException(nameof(sort)),
    };
}
