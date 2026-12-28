using System.Collections.Specialized;
using DiskScope.Core.Analysis;
using DiskScope.Core.Model;
using DiskScope.ViewModels;

namespace DiskScope.Tests;

public sealed class FolderTreeViewModelTests
{
    private readonly FakeUi _ui = new();
    private readonly FolderTreeViewModel _tree;

    public FolderTreeViewModelTests()
    {
        var files = TestTree.Create(
            ("large/video.mp4", 700), ("many/a", 100), ("many/b", 100), ("many/sub/c", 50), ("many/sub/deep/d", 50), ("root.txt", 0));
        _tree = new FolderTreeViewModel(files, new FolderSorter(), _ui, FolderColumns.Load(new FakeSettings()));
    }

    private FolderRowViewModel Row(string name) => _tree.Rows.Single(r => r.Name == name);

    private string Names => string.Join(" ", _tree.Rows.Select(r => new string('.', r.Level) + r.Name));

    [Fact]
    public void Starts_with_the_folders_in_the_root_the_largest_first()
    {
        Assert.Equal("/ .large .many", Names);
        Assert.Equal(("6", "1", "4", "1000 bytes"), (_tree.Rows[0].Files, _tree.Rows[0].DirectFiles, _tree.Rows[0].Folders, _tree.Rows[0].Size));
        Assert.Equal(("4", "2", "2", "300 bytes"), (Row("many").Files, Row("many").DirectFiles, Row("many").Folders, Row("many").Size));
        Assert.Equal((0.3, "30.0 %"), (Row("many").Share, Row("many").ShareText));
        Assert.False(Row("large").HasFolders);
    }

    [Fact]
    public void Opens_and_closes_folders_with_one_change_each()
    {
        _tree.ToggleCommand.Execute(Row("many"));
        _tree.ToggleCommand.Execute(Row("sub"));
        Assert.Equal("/ .large .many ..sub ...deep", Names);

        var changes = new List<NotifyCollectionChangedAction>();
        _tree.Rows.CollectionChanged += (_, e) => changes.Add(e.Action);
        _tree.SelectedRow = Row("deep");
        _tree.ToggleCommand.Execute(Row("many"));
        Assert.Equal("/ .large .many", Names);
        Assert.Equal([NotifyCollectionChangedAction.Remove], changes);
        Assert.Equal("many", _tree.SelectedRow?.Name); // The selected row is gone: the folder it was in takes over

        _tree.ToggleCommand.Execute(Row("many"));
        Assert.Equal("/ .large .many ..sub", Names);
        _tree.Expand(Row("large")); // Has no folders: nothing happens
        Assert.Equal("/ .large .many ..sub", Names);
    }

    [Fact]
    public void Sorting_keeps_open_folders_and_the_selection()
    {
        _tree.ToggleCommand.Execute(Row("many"));
        _tree.SelectedRow = Row("sub");

        _tree.SortByCommand.Execute(FolderSort.Files);
        Assert.Equal("/ .many ..sub .large", Names);
        Assert.Equal(("sub", "Share of files", true), (_tree.SelectedRow?.Name, _tree.ShareHeader, _tree.IsDescending));
        Assert.Equal(4 / 6.0, Row("many").Share);

        _tree.SortByCommand.Execute(FolderSort.Files);
        Assert.Equal("/ .large .many ..sub", Names);

        _tree.SortByCommand.Execute(FolderSort.Name);
        Assert.False(_tree.IsDescending);
        Assert.Equal("Share of size", _tree.ShareHeader);
    }

    [Fact]
    public void Left_arrow_goes_to_the_folder_above()
    {
        _tree.ToggleCommand.Execute(Row("many"));
        _tree.SelectParent(Row("sub"));
        Assert.Equal("many", _tree.SelectedRow?.Name);
        _tree.SelectParent(Row("many"));
        Assert.Equal("/", _tree.SelectedRow?.Name);
        _tree.SelectParent(Row("/"));
        Assert.Equal("/", _tree.SelectedRow?.Name);
    }

    [Fact]
    public void Folders_that_were_not_read_do_not_look_empty()
    {
        var files = TestTree.Create(
            [("users/other", FolderContent.NoAccess), ("users/gone", FolderContent.Unreadable), ("link", FolderContent.Link), ("mount", FolderContent.OtherDrive)],
            ("users/me/a", 100), ("empty/none", 0));
        var tree = new FolderTreeViewModel(files, new FolderSorter(), _ui, _tree.Columns);
        tree.Expand(Get("users"));

        Assert.Equal(("No access", "–", "–", "–", ""), (Get("other").Size, Get("other").Files, Get("other").DirectFiles, Get("other").Folders, Get("other").ShareText));
        Assert.Equal(("Not readable", "Link", "Other drive"), (Get("gone").Size, Get("link").Size, Get("mount").Size));
        Assert.Equal(("0 bytes", "1", "0.0 %"), (Get("empty").Size, Get("empty").Files, Get("empty").ShareText));

        // The folders above say that something is missing; links are left out on purpose
        Assert.Equal(["/", "users", "gone", "other"], tree.Rows.Where(r => r.IsIncomplete).Select(r => r.Name));
        Assert.StartsWith("2 folders below could not be read", Get("users").IncompleteNote);
        Assert.StartsWith("You do not have the rights", Get("other").IncompleteNote);

        FolderRowViewModel Get(string name) => tree.Rows.Single(r => r.Name == name);
    }

    [Fact]
    public async Task Shows_and_copies_the_path()
    {
        await _tree.ShowInFileManagerCommand.ExecuteAsync(Row("many"));
        await _tree.CopyPathCommand.ExecuteAsync(Row("large"));
        Assert.Equal([Row("many").Path], _ui.Shown);
        Assert.Equal([Row("large").Path], _ui.Copied);
        Assert.False(_tree.CopyPathCommand.CanExecute(null));
    }
}
