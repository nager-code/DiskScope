using DiskScope.Core.Analysis.Duplicates;
using DiskScope.Core.Platform;

namespace DiskScope.Core.Tests;

public sealed class DuplicateFinderTests
{
    private const int Large = 200_000;

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static Task<DuplicateResult> FindAsync(TempFolder temp, long minimumSize = 1, IFileFingerprinter? fingerprinter = null, bool hardDisk = false) =>
        new DuplicateFinder(fingerprinter ?? new FileFingerprinter(new SystemFileIdentityReader()), new FakeDrive(hardDisk))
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

        var result = await new DuplicateFinder(new FileFingerprinter(new SystemFileIdentityReader()), new FakeDrive(false)).FindAsync(tree, 1, new DuplicateProgress(), Token);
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
        Assert.Equal((22, 0, 2), (counting.Samples, counting.Probes, counting.WholeFiles));
    }

    /// <summary>Images of disks and the like: the same size, the same start and end, and different in between.</summary>
    [Fact]
    public async Task Large_files_are_compared_at_a_few_places_before_they_are_read_to_the_end()
    {
        const int size = 6 * 1024 * 1024;
        using var temp = new TempFolder();
        var contents = Contents(size, 1);
        temp.AddFile("a", contents);
        temp.AddFile("b", contents);
        for (var i = 0; i < 6; i++)
        {
            // Everything between the start and the end is different
            var other = (byte[])contents.Clone();
            new Random(100 + i).NextBytes(other.AsSpan(64 * 1024, size - 128 * 1024));
            temp.AddFile($"different/{i}", other);
        }
        // One different byte is not found by looking at a few places: these two are read to the end
        var almost = (byte[])contents.Clone();
        almost[size / 2 + 12345] ^= 1;
        temp.AddFile("almost", almost);

        var counting = new CountingFingerprinter(new FileFingerprinter(new SystemFileIdentityReader()));
        var result = await FindAsync(temp, fingerprinter: counting);
        Assert.Equal((9, 9, 3), (counting.Samples, counting.Probes, counting.WholeFiles));
        Assert.Equal(2, Assert.Single(result.Groups).Files.Count);
    }

    [Theory]
    [InlineData(4 * 1024 * 1024 - 1, 0)] // Just too small to be worth it
    [InlineData(4 * 1024 * 1024, 2)]
    public async Task Only_large_files_are_compared_in_the_middle(int size, int probes)
    {
        using var temp = new TempFolder();
        temp.AddFile("a", Contents(size, 1));
        temp.AddFile("b", Contents(size, 1));

        var counting = new CountingFingerprinter(new FileFingerprinter(new SystemFileIdentityReader()));
        var result = await FindAsync(temp, fingerprinter: counting);
        Assert.Equal((probes, 2), (counting.Probes, counting.WholeFiles));
        Assert.Single(result.Groups);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_hard_disk_reads_one_file_after_the_other(bool hardDisk)
    {
        using var temp = new TempFolder();
        for (var i = 0; i < 64; i++) temp.AddFile($"{i % 4}/{i}", Contents(5 * 1024 * 1024 / 16, i % 8));

        var counting = new CountingFingerprinter(new FileFingerprinter(new SystemFileIdentityReader())) { Delay = TimeSpan.FromMilliseconds(2) };
        var result = await FindAsync(temp, fingerprinter: counting, hardDisk: hardDisk);
        Assert.Equal((8, 64), (result.Groups.Count, result.FileCount));
        if (hardDisk) Assert.Equal(1, counting.MostAtTheSameTime);
        else Assert.InRange(counting.MostAtTheSameTime, 2, 8);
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
            new DuplicateFinder(cancelling, new FakeDrive(false)).FindAsync(TestTrees.Scan(temp.Root), 1, new DuplicateProgress(), source.Token));
    }

    private static void CreateHardLink(string link, string file)
    {
        using var process = OperatingSystem.IsWindows()
            ? System.Diagnostics.Process.Start("cmd.exe", $"/c mklink /H \"{link}\" \"{file}\"")
            : System.Diagnostics.Process.Start("ln", [file, link]);
        process.WaitForExit();
        Assert.True(File.Exists(link));
    }

    private sealed class FakeDrive(bool hardDisk) : IDriveTraits
    {
        public bool HasSeekPenalty(string path) => hardDisk;
    }

    private sealed class CountingFingerprinter(IFileFingerprinter inner) : IFileFingerprinter
    {
        private int _samples;
        private int _probes;
        private int _wholeFiles;
        private int _reading;
        private int _mostAtTheSameTime;

        public int Samples => _samples;
        public int Probes => _probes;
        public int WholeFiles => _wholeFiles;
        public int MostAtTheSameTime => _mostAtTheSameTime;
        public Action? BeforeWholeFile { get; init; }

        /// <summary>How long every file takes at least, so that several threads get their turn.</summary>
        public TimeSpan Delay { get; init; }

        public long SampleLength => inner.SampleLength;
        public long ProbedFrom => inner.ProbedFrom;

        public FileSample? ReadSample(string path, long expectedSize)
        {
            Interlocked.Increment(ref _samples);
            return Count(() => inner.ReadSample(path, expectedSize));
        }

        public UInt128? ReadProbes(string path, long expectedSize)
        {
            Interlocked.Increment(ref _probes);
            return Count(() => inner.ReadProbes(path, expectedSize));
        }

        public UInt128? ReadAll(string path, long expectedSize, Action<long> bytesRead, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _wholeFiles);
            BeforeWholeFile?.Invoke();
            return Count(() => inner.ReadAll(path, expectedSize, bytesRead, cancellationToken));
        }

        private T Count<T>(Func<T> read)
        {
            var reading = Interlocked.Increment(ref _reading);
            int most;
            while (reading > (most = _mostAtTheSameTime) && Interlocked.CompareExchange(ref _mostAtTheSameTime, reading, most) != most) { }
            try
            {
                if (Delay > TimeSpan.Zero) Thread.Sleep(Delay);
                return read();
            }
            finally
            {
                Interlocked.Decrement(ref _reading);
            }
        }
    }
}
