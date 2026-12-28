using DiskScope.Core.Analysis;
using DiskScope.Core.Model;

namespace DiskScope.Core.Tests;

public sealed class LargestFilesFinderTests
{
    private static readonly FileSystemTree Tree = TestTrees.Create(
        ("small.txt", 1), ("Videos/holiday.MP4", 900), ("Videos/Old/party.mp4", 800), ("Music/song.mp3", 50), ("mp4 notes.txt", 60), ("same.txt", 60));

    private static string[] Find(int count, string pattern = "", string folder = "") =>
        new LargestFilesFinder().Find(Tree, new LargestFilesQuery(count, pattern, Tree.Folder(folder)), TestContext.Current.CancellationToken).Select(Tree.GetFileName).ToArray();

    [Fact]
    public void From_large_to_small()
    {
        Assert.Equal(["holiday.MP4", "party.mp4", "mp4 notes.txt", "same.txt"], Find(4));
        Assert.Equal(6, Find(100).Length);
        Assert.Empty(Find(0));
    }

    [Fact]
    public void Filters_by_name()
    {
        Assert.Equal(["holiday.MP4", "party.mp4", "mp4 notes.txt"], Find(9, "mp4"));
        Assert.Equal(["holiday.MP4", "party.mp4"], Find(9, " *.mp4 "));
        Assert.Equal(["song.mp3"], Find(1, "s?ng.*"));
        Assert.Empty(Find(9, "nothing"));
    }

    [Fact]
    public void Filters_by_folder() => Assert.Equal(["holiday.MP4", "party.mp4"], Find(9, folder: "Videos"));

    [Fact]
    public void The_space_on_the_drive_decides()
    {
        var builder = new FileSystemTreeBuilder("/", 0) { KnowsSizeOnDrive = true };
        var buffer = builder.CreateBuffer();
        buffer.AddFile(0, buffer.StoreName("holes.bin"), 1_000_000, 0, 0);
        buffer.AddFile(0, buffer.StoreName("compressed.bin"), 900_000, 5000, 0);
        buffer.AddFile(0, buffer.StoreName("plain.bin"), 6000, 8192, 0);
        var tree = builder.Build(TestContext.Current.CancellationToken);

        Assert.Equal(["plain.bin", "compressed.bin", "holes.bin"], new LargestFilesFinder().Find(tree, new LargestFilesQuery(3), TestContext.Current.CancellationToken).Select(tree.GetFileName));
    }

    [Fact]
    public void Can_be_cancelled() =>
        Assert.ThrowsAny<OperationCanceledException>(() => new LargestFilesFinder().Find(Tree, new LargestFilesQuery(3), new CancellationToken(true)));

    [Fact]
    public void Agrees_with_sorting_everything()
    {
        var random = new Random(1);
        var files = Enumerable.Range(0, 5000).Select(i => ($"{i % 7}/{i}", random.NextInt64(1000))).ToArray();
        var tree = TestTrees.Create(files);
        var expected = Enumerable.Range(0, 5000).OrderByDescending(i => tree.Files[i].Size).ThenBy(i => i).Take(300);
        Assert.Equal(expected, new LargestFilesFinder().Find(tree, new LargestFilesQuery(300), TestContext.Current.CancellationToken));
    }
}
