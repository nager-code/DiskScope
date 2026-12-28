using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DiskScope.Controls;
using DiskScope.Core.Analysis;
using DiskScope.Core.Model;
using DiskScope.Services;

namespace DiskScope.ViewModels;

/// <summary>
/// How many files are in which folder, as a tree. The tree is a flat list of the rows that are visible, so that the
/// window only has to draw the few that are on the screen, however large a drive is.
/// </summary>
public sealed partial class FolderTreeViewModel : ObservableObject
{
    private readonly FileSystemTree _tree;
    private readonly IFolderSorter _sorter;
    private readonly IUiServices _ui;

    public FolderTreeViewModel(FileSystemTree tree, IFolderSorter sorter, IUiServices ui, TableColumns columns)
    {
        _tree = tree;
        _sorter = sorter;
        _ui = ui;
        Columns = columns;
        Rebuild(new HashSet<int> { FileSystemTree.Root });
        SelectedRow = Rows[0];
    }

    public RowCollection<FolderRowViewModel> Rows { get; } = [];

    /// <summary>The columns of the table, the same for every drive and folder.</summary>
    public TableColumns Columns { get; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ShowLargestFilesCommand), nameof(ShowInFileManagerCommand), nameof(CopyPathCommand))]
    public partial FolderRowViewModel? SelectedRow { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShareHeader))]
    public partial FolderSort Sort { get; private set; } = FolderSort.Size;

    [ObservableProperty]
    public partial bool IsDescending { get; private set; } = true;

    public string ShareHeader => ShowsShareOfFiles ? "Share of files" : "Share of size";

    /// <summary>What the sizes of the folders are: that depends on what the scan could find out.</summary>
    public string SizeNote => _tree.KnowsSizeOnDrive
        ? "Space that the folder and everything below it take on the drive. Compressed files and files with holes count with what they really take, and a file with several names (hard links) counts once."
        : "Size of the contents of all files in the folder and in everything below it. They can take less space on the drive, and a file with several names (hard links) counts for each of them.";

    /// <summary>Raised when the largest files of a folder are asked for.</summary>
    public event Action<int>? LargestFilesRequested;

    private bool ShowsShareOfFiles => Sort is FolderSort.Files or FolderSort.DirectFiles;

    /// <summary>Sorts by a column; a second time, the other way round.</summary>
    [RelayCommand]
    private void SortBy(FolderSort sort)
    {
        // Names start with A, everything else with the largest
        IsDescending = sort == Sort ? !IsDescending : sort != FolderSort.Name;
        Sort = sort;

        var selected = SelectedRow?.Folder;
        Rebuild(Rows.Where(r => r.IsExpanded).Select(r => r.Folder).ToHashSet());
        SelectedRow = Rows.FirstOrDefault(r => r.Folder == selected);
    }

    [RelayCommand]
    private void ResetColumns() => Columns.Reset();

    [RelayCommand]
    private void Toggle(FolderRowViewModel row)
    {
        if (row.IsExpanded) Collapse(row);
        else Expand(row);
    }

    public void Expand(FolderRowViewModel row)
    {
        var index = Rows.IndexOf(row);
        if (index < 0 || row.IsExpanded || !row.HasFolders) return;
        row.IsExpanded = true;
        Rows.InsertRange(index + 1, CreateRows(row));
    }

    public void Collapse(FolderRowViewModel row)
    {
        var index = Rows.IndexOf(row);
        if (index < 0 || !row.IsExpanded) return;
        row.IsExpanded = false;
        var end = index + 1;
        while (end < Rows.Count && Rows[end].Level > row.Level) end++;
        if (SelectedRow is { } selected && Rows.IndexOf(selected) is var s && s > index && s < end) SelectedRow = row;
        Rows.RemoveRange(index + 1, end - index - 1);
    }

    /// <summary>Selects the folder that a row is in, as the left arrow key does on a closed folder.</summary>
    public void SelectParent(FolderRowViewModel row)
    {
        for (var i = Rows.IndexOf(row) - 1; i >= 0; i--)
        {
            if (Rows[i].Level >= row.Level) continue;
            SelectedRow = Rows[i];
            return;
        }
    }

    [RelayCommand(CanExecute = nameof(HasRow))]
    private void ShowLargestFiles(FolderRowViewModel? row) => LargestFilesRequested?.Invoke(row!.Folder);

    [RelayCommand(CanExecute = nameof(HasRow))]
    private Task ShowInFileManagerAsync(FolderRowViewModel? row) => _ui.ShowInFileManagerAsync(row!.Path);

    [RelayCommand(CanExecute = nameof(HasRow))]
    private Task CopyPathAsync(FolderRowViewModel? row) => _ui.CopyTextAsync(row!.Path);

    private static bool HasRow(FolderRowViewModel? row) => row is not null;

    private void Rebuild(IReadOnlySet<int> expanded)
    {
        var rows = new List<FolderRowViewModel>();
        // The folders still to be shown, the next one on top
        var next = new Stack<FolderRowViewModel>();
        next.Push(CreateRow(FileSystemTree.Root, 0));
        while (next.TryPop(out var row))
        {
            rows.Add(row);
            if (!expanded.Contains(row.Folder) || !row.HasFolders) continue;
            row.IsExpanded = true;
            foreach (var child in CreateRows(row).Reverse()) next.Push(child);
        }
        Rows.ReplaceAll(rows);
    }

    private IReadOnlyList<FolderRowViewModel> CreateRows(FolderRowViewModel parent) =>
        Array.ConvertAll(_sorter.GetSubfolders(_tree, parent.Folder, Sort, IsDescending), f => CreateRow(f, parent.Level + 1));

    private FolderRowViewModel CreateRow(int folder, int level) => new(_tree, folder, level, ShowsShareOfFiles);
}
