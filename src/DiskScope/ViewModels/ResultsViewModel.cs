using CommunityToolkit.Mvvm.ComponentModel;

namespace DiskScope.ViewModels;

public enum ResultsTab
{
    Folders,
    LargestFiles,
    Duplicates,
}

/// <summary>The three views of a finished scan.</summary>
public sealed partial class ResultsViewModel : ObservableObject, IDisposable
{
    public ResultsViewModel(FolderTreeViewModel folders, LargestFilesViewModel largestFiles, DuplicatesViewModel duplicates)
    {
        Folders = folders;
        LargestFiles = largestFiles;
        Duplicates = duplicates;
        Folders.LargestFilesRequested += folder =>
        {
            LargestFiles.ShowFolder(folder);
            Tab = ResultsTab.LargestFiles;
        };
    }

    public FolderTreeViewModel Folders { get; }

    public LargestFilesViewModel LargestFiles { get; }

    public DuplicatesViewModel Duplicates { get; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsFolders), nameof(IsLargestFiles), nameof(IsDuplicates))]
    public partial ResultsTab Tab { get; set; }

    public bool IsFolders
    {
        get => Tab == ResultsTab.Folders;
        set => Select(ResultsTab.Folders, value);
    }

    public bool IsLargestFiles
    {
        get => Tab == ResultsTab.LargestFiles;
        set => Select(ResultsTab.LargestFiles, value);
    }

    public bool IsDuplicates
    {
        get => Tab == ResultsTab.Duplicates;
        set => Select(ResultsTab.Duplicates, value);
    }

    public void Dispose() => Duplicates.Dispose();

    // A radio button also reports when it is switched off, which the one switched on already covers
    private void Select(ResultsTab tab, bool isSelected)
    {
        if (isSelected) Tab = tab;
    }
}
