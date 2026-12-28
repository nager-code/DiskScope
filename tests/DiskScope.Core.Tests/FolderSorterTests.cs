using DiskScope.Core.Analysis;
using DiskScope.Core.Model;

namespace DiskScope.Core.Tests;

public sealed class FolderSorterTests
{
    private static readonly FileSystemTree Tree = TestTrees.Create(
        ("beta/1", 5), ("beta/2", 5), ("beta/sub/3", 5), ("Alpha/1", 500), ("gamma/x/1", 1), ("gamma/y/1", 1), ("gamma/z/1", 1), ("gamma/z/2", 1));

    [Theory]
    [InlineData(FolderSort.Name, false, "Alpha beta gamma")]
    [InlineData(FolderSort.Name, true, "gamma beta Alpha")]
    [InlineData(FolderSort.Size, true, "Alpha beta gamma")]
    [InlineData(FolderSort.Files, true, "gamma beta Alpha")]
    [InlineData(FolderSort.DirectFiles, true, "beta Alpha gamma")]
    [InlineData(FolderSort.Folders, true, "gamma beta Alpha")]
    [InlineData(FolderSort.Folders, false, "Alpha beta gamma")]
    [InlineData(FolderSort.Modified, true, "Alpha beta gamma")] // All the same: by name
    public void Sorts_the_folders_in_a_folder(FolderSort sort, bool descending, string expected) =>
        Assert.Equal(expected.Split(' '), new FolderSorter().GetSubfolders(Tree, FileSystemTree.Root, sort, descending).Select(Tree.GetFolderName));
}
