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
