using DiskScope.Core.Model;

namespace DiskScope.Core.Analysis;

public enum FolderSort
{
    Name,
    Size,
    Files,
    DirectFiles,
    Folders,
    Modified,
}

public interface IFolderSorter
{
    /// <summary>The folders directly in a folder, in the order asked for, as indexes into <see cref="FileSystemTree.Folders"/>.</summary>
    int[] GetSubfolders(FileSystemTree tree, int folder, FolderSort sort, bool descending);
}
