using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DiskScope.Core.Analysis;
using DiskScope.Core.Model;
using DiskScope.Services;

namespace DiskScope.ViewModels;

/// <summary>The largest files of the scan, or of one folder.</summary>
public sealed partial class LargestFilesViewModel : ObservableObject
{
    private const int MaxFiles = 1000;

    private readonly FileSystemTree _tree;
    private readonly ILargestFilesFinder _finder;
    private readonly IUiServices _ui;
    private int _folder = FileSystemTree.Root;

    // Only the answer to the last question is shown: the search for the one before is stopped
    private CancellationTokenSource? _search;

    public LargestFilesViewModel(FileSystemTree tree, ILargestFilesFinder finder, IUiServices ui)
    {
        _tree = tree;
        _finder = finder;
        _ui = ui;
        Refresh();
    }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEmpty))]
    public partial IReadOnlyList<FileRowViewModel> Rows { get; private set; } = [];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ShowInFileManagerCommand), nameof(CopyPathCommand))]
    public partial FileRowViewModel? SelectedRow { get; set; }

    [ObservableProperty]
    public partial string NamePattern { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsEmpty))]
    public partial bool IsLoaded { get; private set; }

    public bool IsEmpty => IsLoaded && Rows.Count == 0;

    public bool HasFolder => _folder != FileSystemTree.Root;

    public string FolderText => _tree.GetFolderPath(_folder);

    /// <summary>Whether the scan knows the space that files take on the drive. The list is ordered by it then.</summary>
    public bool ShowsSizeOnDrive => _tree.KnowsSizeOnDrive;

    /// <summary>The search that runs at the moment.</summary>
    internal Task Current { get; private set; } = Task.CompletedTask;

    /// <summary>Shows the largest files of one folder and everything below it, whatever was filtered before.</summary>
    public void ShowFolder(int folder)
    {
        _folder = folder;
        NamePattern = string.Empty;
        OnPropertyChanged(nameof(HasFolder));
        OnPropertyChanged(nameof(FolderText));
        Refresh();
    }

    partial void OnNamePatternChanged(string value) => Refresh();

    [RelayCommand]
    private void ShowAllFolders() => ShowFolder(FileSystemTree.Root);

    [RelayCommand(CanExecute = nameof(HasRow))]
    private Task ShowInFileManagerAsync(FileRowViewModel? row) => _ui.ShowInFileManagerAsync(row!.Path);

    [RelayCommand(CanExecute = nameof(HasRow))]
    private Task CopyPathAsync(FileRowViewModel? row) => _ui.CopyTextAsync(row!.Path);

    private static bool HasRow(FileRowViewModel? row) => row is not null;

    private void Refresh() => Current = RefreshAsync();

    private async Task RefreshAsync()
    {
        using var search = new CancellationTokenSource();
        Interlocked.Exchange(ref _search, search)?.Cancel();
        var query = new LargestFilesQuery(MaxFiles, NamePattern, _folder);
        IReadOnlyList<int> files;
        try
        {
            files = await Task.Run(() => _finder.Find(_tree, query, search.Token), search.Token);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        finally
        {
            Interlocked.CompareExchange(ref _search, null, search);
        }
        if (search.IsCancellationRequested) return;

        var largest = files.Count > 0 ? _tree.Files[files[0]].SizeOnDrive : 0;
        Rows = files.Select(f => new FileRowViewModel(_tree, f, largest)).ToList();
        IsLoaded = true;
    }
}
