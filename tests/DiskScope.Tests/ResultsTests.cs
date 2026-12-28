using DiskScope.Core.Analysis;
using DiskScope.Core.Analysis.Duplicates;
using DiskScope.ViewModels;

namespace DiskScope.Tests;

public sealed class ResultsTests
{
    private static readonly Core.Model.FileSystemTree Tree = TestTree.Create(
        ("Videos/holiday.mp4", 1000), ("Videos/copy of holiday.mp4", 1000), ("Music/song.mp3", 250), ("note.txt", 10));

    [Fact]
    public async Task Largest_files_can_be_filtered()
    {
        var files = new LargestFilesViewModel(Tree, new LargestFilesFinder(), new FakeUi());
        await files.Current;
        Assert.Equal(["holiday.mp4", "copy of holiday.mp4", "song.mp3", "note.txt"], files.Rows.Select(r => r.Name));
        Assert.Equal([1, 1, 0.25, 0.01], files.Rows.Select(r => r.Share));

        files.NamePattern = "*.mp3";
        await files.Current;
        Assert.Equal("song.mp3", Assert.Single(files.Rows).Name);

        files.NamePattern = "nothing like this";
        await files.Current;
        Assert.True(files.IsEmpty);
    }

    [Fact]
    public async Task Largest_files_are_those_that_take_the_most_space_on_the_drive()
    {
        var tree = DriveTree.Create(("holes.bin", 1 << 30, 0), ("compressed.bin", 1 << 20, 2048), ("plain.bin", 4000, 4096));
        var files = new LargestFilesViewModel(tree, new LargestFilesFinder(), new FakeUi());
        await files.Current;

        Assert.True(files.ShowsSizeOnDrive);
        Assert.Equal(["plain.bin", "compressed.bin", "holes.bin"], files.Rows.Select(r => r.Name));
        Assert.Equal(["3.9 KB", "1.0 MB", "1.0 GB"], files.Rows.Select(r => r.Size));
        Assert.Equal(["4.0 KB", "2.0 KB", "0 bytes"], files.Rows.Select(r => r.SizeOnDrive));
        Assert.Equal([1, 0.5, 0], files.Rows.Select(r => r.Share));

        // A scan that only knows the contents has no such column
        files = new LargestFilesViewModel(Tree, new LargestFilesFinder(), new FakeUi());
        await files.Current;
        Assert.False(files.ShowsSizeOnDrive);
        Assert.False(files.Rows[0].ShowsSizeOnDrive);
    }

    [Fact]
    public async Task A_new_question_stops_the_search_for_the_one_before()
    {
        var finder = new SlowFinder();
        var files = new LargestFilesViewModel(Tree, finder, new FakeUi());
        var first = files.Current;
        await finder.Started.Task;

        files.NamePattern = "*.mp3";
        await first;
        await files.Current;
        Assert.Equal(1, finder.Cancelled);
        Assert.Equal("song.mp3", Assert.Single(files.Rows).Name);
    }

    [Fact]
    public async Task A_failed_search_for_duplicates_is_told()
    {
        var finder = new FakeDuplicates();
        var duplicates = new DuplicatesViewModel(Tree, finder, new FakeSettings(), new FakeUi());
        var search = duplicates.FindCommand.ExecuteAsync(null);
        finder.Next.SetException(new IOException("The drive is gone."));
        await search;
        Assert.Equal((true, "The search failed: The drive is gone.", false), (duplicates.HasError, duplicates.ErrorText, duplicates.IsSearching));

        // The next search starts without it
        search = duplicates.FindCommand.ExecuteAsync(null);
        Assert.False(duplicates.HasError);
        duplicates.FindCancelCommand.Execute(null);
        await search;
    }

    /// <summary>The first search waits until it is stopped; the ones after it answer at once.</summary>
    private sealed class SlowFinder : ILargestFilesFinder
    {
        private int _searches;

        public TaskCompletionSource Started { get; } = new();
        public int Cancelled { get; private set; }

        public IReadOnlyList<int> Find(Core.Model.FileSystemTree tree, LargestFilesQuery query, CancellationToken cancellationToken = default)
        {
            if (Interlocked.Increment(ref _searches) > 1) return new LargestFilesFinder().Find(tree, query, cancellationToken);
            Started.SetResult();
            if (cancellationToken.WaitHandle.WaitOne(TimeSpan.FromSeconds(10))) Cancelled++;
            cancellationToken.ThrowIfCancellationRequested();
            return [];
        }
    }

    [Fact]
    public async Task Folder_tree_leads_to_the_largest_files_of_a_folder()
    {
        var results = Results.Create(new(Tree, Core.Scanning.ScanMethod.Folders, 0, TimeSpan.Zero));
        results.LargestFiles.NamePattern = "*.txt"; // Must not hide what is asked for now
        results.Folders.ShowLargestFilesCommand.Execute(results.Folders.Rows.Single(r => r.Name == "Music"));
        await results.LargestFiles.Current;

        Assert.True(results.IsLargestFiles);
        Assert.False(results.IsFolders);
        Assert.True(results.LargestFiles.HasFolder);
        Assert.Equal("song.mp3", Assert.Single(results.LargestFiles.Rows).Name);

        results.LargestFiles.ShowAllFoldersCommand.Execute(null);
        await results.LargestFiles.Current;
        Assert.False(results.LargestFiles.HasFolder);
        Assert.Equal(4, results.LargestFiles.Rows.Count);
    }

    [Fact]
    public async Task Duplicates_are_shown_in_groups()
    {
        var finder = new FakeDuplicates();
        var settings = new FakeSettings();
        var duplicates = new DuplicatesViewModel(Tree, finder, settings, new FakeUi());
        Assert.True(duplicates.IsIntroVisible);
        Assert.Equal(1024 * 1024, duplicates.MinimumSize.Size);

        duplicates.MinimumSize = DuplicatesViewModel.MinimumSizes[0];
        Assert.Equal((1L, 1), (settings.Current.MinimumDuplicateSize, settings.Saves));

        var search = duplicates.FindCommand.ExecuteAsync(null);
        Assert.True(duplicates.IsSearching);
        finder.Next.SetResult(new DuplicateResult([new DuplicateGroup(1000, FilesOf("Videos"))], 1, TimeSpan.FromSeconds(75)));
        await search;

        Assert.True(duplicates.IsResultVisible);
        Assert.Equal(1, finder.MinimumSize);
        Assert.Equal("1000 bytes", duplicates.WastedText);
        Assert.Equal("could be freed by keeping one of each: 2 files in 1 group, compared in 1 min 15 s", duplicates.SummaryText);
        Assert.Equal("1 file could not be read and is left out", duplicates.UnreadableText);
        Assert.Collection(duplicates.Rows,
            r => Assert.Equal("2 × 1000 bytes", Assert.IsType<DuplicateGroupRowViewModel>(r).Detail),
            r => Assert.EndsWith("holiday.mp4", Assert.IsType<DuplicateFileRowViewModel>(r).Path),
            r => Assert.EndsWith("copy of holiday.mp4", Assert.IsType<DuplicateFileRowViewModel>(r).Path));
    }

    [Fact]
    public async Task Search_for_duplicates_can_be_cancelled()
    {
        var duplicates = new DuplicatesViewModel(Tree, new FakeDuplicates(), new FakeSettings(), new FakeUi());
        var search = duplicates.FindCommand.ExecuteAsync(null);
        duplicates.FindCancelCommand.Execute(null);
        await search;
        Assert.True(duplicates.IsIntroVisible);
        Assert.False(duplicates.IsSearching);
    }

    private static int[] FilesOf(string folder)
    {
        for (var i = 0; i < Tree.Folders.Length; i++)
        {
            if (Tree.GetFolderName(i) == folder) return Enumerable.Range(Tree.Folders[i].FirstFile, Tree.Folders[i].FileCount).ToArray();
        }
        throw new ArgumentException(folder);
    }
}
