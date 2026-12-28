using DiskScope.Core.Analysis.Duplicates;
using DiskScope.Core.Platform;

namespace DiskScope.Core.Tests;

public sealed class DuplicateFinderTests
{
    private const int Large = 200_000;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static Task<DuplicateResult> FindAsync(TempFolder temp, long minimumSize = 1, IFileFingerprinter? fingerprinter = null) =>
        new DuplicateFinder(fingerprinter ?? new FileFingerprinter(new SystemFileIdentityReader()))
            .FindAsync(TestTrees.Scan(temp.Root), minimumSize, new DuplicateProgress(), Token);

    private static byte[] Contents(int size, int seed)
    {
        var contents = new byte[size];
        new Random(seed).NextBytes(contents);
        return contents;
    }

    [Theory]
    [InlineData(1)]
    [InlineData(32 * 1024)]     // Just covered by the sample
    [InlineData(32 * 1024 + 1)] // Just not
    [InlineData(3 * 1024 * 1024 + 5)]
    public async Task Finds_files_with_the_same_contents(int size)
    {
        using var temp = new TempFolder();
        temp.AddFile("a.bin", Contents(size, 1));
        temp.AddFile("folder/another name.txt", Contents(size, 1));
        temp.AddFile("folder/deep/third", Contents(size, 1));
        temp.AddFile("other.bin", Contents(size + 1, 1));

        var result = await FindAsync(temp);
        var group = Assert.Single(result.Groups);
        Assert.Equal((size, 3, 2L * size), (group.FileSize, group.Files.Count, result.WastedSize));
        Assert.Equal(0, result.Unreadable);
    }

    [Fact]
    public async Task One_different_byte_in_the_middle_is_enough()
    {
        using var temp = new TempFolder();
        var contents = Contents(Large, 1);
        temp.AddFile("a", contents);
        temp.AddFile("b", contents);
        contents[Large / 2] ^= 1;
        temp.AddFile("c", contents);

        var result = await FindAsync(temp);
        Assert.Equal(2, Assert.Single(result.Groups).Files.Count);
    }

    [Fact]
    public async Task Groups_with_the_most_wasted_space_come_first()
    {
        using var temp = new TempFolder();
        foreach (var name in new[] { "1", "2" }) temp.AddFile("large/" + name, Contents(Large, 1));
        foreach (var name in new[] { "1", "2", "3", "4" }) temp.AddFile("many/" + name, Contents(Large - 1, 2));

        var result = await FindAsync(temp);
        Assert.Equal([3L * (Large - 1), Large], result.Groups.Select(g => g.WastedSize));
        Assert.Equal(6, result.FileCount);
    }

    [Fact]
    public async Task Small_and_empty_files_are_ignored()
    {
        using var temp = new TempFolder();
        temp.AddFile("empty 1", 0);
        temp.AddFile("empty 2", 0);
        temp.AddFile("small 1", 99);
        temp.AddFile("small 2", 99);
        Assert.Empty((await FindAsync(temp, minimumSize: 100)).Groups);
        Assert.Single((await FindAsync(temp, minimumSize: 99)).Groups);
        Assert.Single((await FindAsync(temp, minimumSize: 0)).Groups);
    }

    [Theory]
    [InlineData(10)]
    [InlineData(Large)]
    public async Task Hard_links_are_no_duplicates(int size)
    {
        using var temp = new TempFolder();
        var file = temp.AddFile("file", Contents(size, 1));
        CreateHardLink(temp.Path("link"), file);
        Assert.Empty((await FindAsync(temp)).Groups);

        temp.AddFile("copy", Contents(size, 1));
        Assert.Equal(2, Assert.Single((await FindAsync(temp)).Groups).Files.Count);
    }

    [Fact]
    public async Task Files_that_have_changed_since_the_scan_are_left_out()
    {
        using var temp = new TempFolder();
        foreach (var name in new[] { "a", "b", "deleted", "grown" }) temp.AddFile(name, Contents(Large, 1));
        var tree = TestTrees.Scan(temp.Root);
        File.Delete(temp.Path("deleted"));
        File.AppendAllText(temp.Path("grown"), "more");

        var result = await new DuplicateFinder(new FileFingerprinter(new SystemFileIdentityReader())).FindAsync(tree, 1, new DuplicateProgress(), Token);
        Assert.Equal(["a", "b"], Assert.Single(result.Groups).Files.Select(tree.GetFileName).Order());
        Assert.Equal(2, result.Unreadable);
    }

    [Fact]
    public async Task Only_files_that_look_alike_are_read_to_the_end()
    {
        using var temp = new TempFolder();
        for (var i = 0; i < 20; i++) temp.AddFile($"different/{i}", Contents(Large, i));
        temp.AddFile("a", Contents(Large + 1, 1));
        temp.AddFile("b", Contents(Large + 1, 1));
        temp.AddFile("unique size", Contents(Large + 2, 1));

        var counting = new CountingFingerprinter(new FileFingerprinter(new SystemFileIdentityReader()));
        await FindAsync(temp, fingerprinter: counting);
        Assert.Equal((22, 2), (counting.Samples, counting.WholeFiles));
    }

    [Fact]
    public async Task Can_be_cancelled()
    {
        using var temp = new TempFolder();
        temp.AddFile("a", Contents(Large, 1));
        temp.AddFile("b", Contents(Large, 1));
        using var source = new CancellationTokenSource();
        var cancelling = new CountingFingerprinter(new FileFingerprinter(new SystemFileIdentityReader())) { BeforeWholeFile = source.Cancel };
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            new DuplicateFinder(cancelling).FindAsync(TestTrees.Scan(temp.Root), 1, new DuplicateProgress(), source.Token));
    }

    private static void CreateHardLink(string link, string file)
    {
        using var process = OperatingSystem.IsWindows()
            ? System.Diagnostics.Process.Start("cmd.exe", $"/c mklink /H \"{link}\" \"{file}\"")
            : System.Diagnostics.Process.Start("ln", [file, link]);
        process.WaitForExit();
        Assert.True(File.Exists(link));
    }

    private sealed class CountingFingerprinter(IFileFingerprinter inner) : IFileFingerprinter
    {
        private int _samples;
        private int _wholeFiles;

        public int Samples => _samples;
        public int WholeFiles => _wholeFiles;
        public Action? BeforeWholeFile { get; init; }
        public long SampleLength => inner.SampleLength;

        public FileSample? ReadSample(string path, long expectedSize)
        {
            Interlocked.Increment(ref _samples);
            return inner.ReadSample(path, expectedSize);
        }

        public UInt128? ReadAll(string path, long expectedSize, Action<long> bytesRead, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _wholeFiles);
            BeforeWholeFile?.Invoke();
            return inner.ReadAll(path, expectedSize, bytesRead, cancellationToken);
        }
    }
}
