using DiskScope.Core.Model;

namespace DiskScope.Core.Tests;

public sealed class FileSystemTreeBuilderTests
{
    [Fact]
    public void Totals_include_everything_below_a_folder()
    {
        var tree = TestTrees.Create(("a.txt", 1), ("Docs/b.txt", 10), ("Docs/Old/c.txt", 100), ("Docs/Old/d.txt", 1000), ("Music/e.mp3", 10000));

        var root = tree.Folders[FileSystemTree.Root];
        Assert.Equal((5, 1, 3, 2, 11111L), (root.TotalFiles, root.FileCount, root.TotalFolders, root.FolderCount, root.TotalSize));
        var docs = tree.Folders[tree.Folder("Docs")];
        Assert.Equal((3, 1, 1, 1110L), (docs.TotalFiles, docs.FileCount, docs.TotalFolders, docs.TotalSize));
        Assert.Equal(1000, tree.File("Docs/Old/d.txt").Size);
    }

    [Fact]
    public void Folders_take_the_space_on_the_drive_and_not_the_size_of_the_contents()
    {
        var builder = new FileSystemTreeBuilder("/", 0) { KnowsSizeOnDrive = true, RootSizeOnDrive = 4000 };
        var buffer = builder.CreateBuffer();
        buffer.AddFolder(1, 0, buffer.StoreName("folder"), 0, sizeOnDrive: 300);
        buffer.AddFile(1, buffer.StoreName("compressed"), 1_000_000, 20, 0);
        buffer.AddFile(0, buffer.StoreName("plain"), 5, 4096, 0);

        var tree = builder.Build(TestContext.Current.CancellationToken);
        Assert.True(tree.KnowsSizeOnDrive);
        Assert.Equal((1_000_000L, 20L), (tree.File("folder/compressed").Size, tree.File("folder/compressed").SizeOnDrive));
        Assert.Equal((320L, 4000L + 4096 + 320), (tree.Folders[tree.Folder("folder")].TotalSize, tree.Folders[FileSystemTree.Root].TotalSize));
        Assert.False(TestTrees.Create(("a", 1)).KnowsSizeOnDrive);
    }

    /// <summary>
    /// Several names of one file take its space once. It goes to the name that is closest to the root, whichever
    /// thread found which name, so that two scans of the same drive show the same.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_file_with_several_names_takes_its_space_once(bool otherOrder)
    {
        var builder = new FileSystemTreeBuilder("/", 0) { KnowsSizeOnDrive = true };
        var first = builder.CreateBuffer();
        var second = builder.CreateBuffer();
        var (deep, top) = otherOrder ? (second, first) : (first, second);
        first.AddFolder(1, 0, first.StoreName("a"), 0);
        first.AddFolder(2, 1, first.StoreName("b"), 0);
        deep.AddFile(2, deep.StoreName("deep name"), 500, 4096, 0, identity: 77);
        deep.AddFile(2, deep.StoreName("another file"), 500, 4096, 0, identity: 78);
        top.AddFile(1, top.StoreName("name further up"), 500, 4096, 0, identity: 77);
        top.AddFile(1, top.StoreName("no other name"), 500, 4096, 0);
        top.AddFile(1, top.StoreName("no other name either"), 500, 4096, 0);

        var tree = builder.Build(TestContext.Current.CancellationToken);
        Assert.Equal((4096L, 0L), (tree.File("a/name further up").SizeOnDrive, tree.File("a/b/deep name").SizeOnDrive));
        Assert.Equal((500L, 4096L), (tree.File("a/b/deep name").Size, tree.File("a/b/another file").SizeOnDrive));
        Assert.Equal((4 * 4096L, 4096L, 5), (tree.Folders[0].TotalSize, tree.Folders[tree.Folder("a/b")].TotalSize, tree.Folders[0].TotalFiles));
    }

    [Fact]
    public void Paths_are_joined_to_the_root()
    {
        var s = Path.DirectorySeparatorChar;
        var tree = TestTrees.Create(("Docs/Old/c.txt", 1));
        Assert.Equal($"{s}Docs{s}Old{s}c.txt", tree.GetFilePath(0));
        Assert.Equal($"{s}Docs{s}Old", tree.GetFolderPath(tree.Folder("Docs/Old")));
        Assert.Equal($"{s}", tree.GetFolderPath(FileSystemTree.Root));

        var builder = new FileSystemTreeBuilder("base", 0);
        var buffer = builder.CreateBuffer();
        buffer.AddFile(0, buffer.StoreName("x"), 1, 0);
        Assert.Equal($"base{s}x", builder.Build(TestContext.Current.CancellationToken).GetFilePath(0));
    }

    [Fact]
    public void Folders_can_come_in_any_order_and_from_several_threads()
    {
        var builder = new FileSystemTreeBuilder("/", 5);
        var first = builder.CreateBuffer();
        var second = builder.CreateBuffer();
        first.AddFile(90, first.StoreName("deep"), 7, 0);
        first.AddFolder(90, 40, first.StoreName("child"), 0);
        second.AddFolder(40, 5, second.StoreName("parent"), 0);

        var tree = builder.Build(TestContext.Current.CancellationToken);
        Assert.Equal(7, tree.File("parent/child/deep").Size);
        Assert.Equal(7, tree.Folders[FileSystemTree.Root].TotalSize);
    }

    [Fact]
    public void What_is_not_connected_to_the_root_is_left_out()
    {
        var builder = new FileSystemTreeBuilder("/", 0);
        var buffer = builder.CreateBuffer();
        buffer.AddFolder(1, 0, buffer.StoreName("good"), 0);
        buffer.AddFolder(1, 0, buffer.StoreName("same number again"), 0);
        buffer.AddFolder(2, 3, buffer.StoreName("circle"), 0);
        buffer.AddFolder(3, 2, buffer.StoreName("circle too"), 0);
        buffer.AddFolder(4, 77, buffer.StoreName("no parent"), 0);
        buffer.AddFolder(5, -1, buffer.StoreName("no parent either"), 0);
        buffer.AddFolder(0, 1, buffer.StoreName("the root in a folder"), 0);
        buffer.AddFile(1, buffer.StoreName("kept"), 1, 0);
        foreach (var folder in new[] { 2, 4, 77, 5000, -1 }) buffer.AddFile(folder, buffer.StoreName("lost"), 1, 0);

        var tree = builder.Build(TestContext.Current.CancellationToken);
        Assert.Equal(2, tree.Folders.Length);
        Assert.Equal("good", tree.GetFolderName(1));
        Assert.Equal(1, tree.Folders[FileSystemTree.Root].TotalFiles);
    }

    [Fact]
    public void Names_stay_apart_when_there_are_many()
    {
        // More characters than fit into one block of the name store
        var files = Enumerable.Range(0, 20_000).Select(i => ($"a file with a rather long name {i}.txt", (long)i)).ToArray();
        var tree = TestTrees.Create(files);
        for (var i = 0; i < files.Length; i++) Assert.Equal(files[i].Item1, tree.GetFileName(i));
    }
}
