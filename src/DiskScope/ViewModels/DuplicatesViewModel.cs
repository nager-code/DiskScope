using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DiskScope.Core;
using DiskScope.Core.Analysis.Duplicates;
using DiskScope.Core.Model;
using DiskScope.Services;

namespace DiskScope.ViewModels;

/// <summary>A choice of which files the search for duplicates looks at.</summary>
public sealed record MinimumSizeOption(string Text, long Size);

/// <summary>
/// Files with the same contents. The search reads files, which takes far longer than the scan, so it only starts when
/// the user asks for it.
/// </summary>
public sealed partial class DuplicatesViewModel : ObservableObject, IDisposable
{
    private readonly FileSystemTree _tree;
    private readonly IDuplicateFinder _finder;
    private readonly ISettingsStore _settings;
    private readonly IUiServices _ui;

    public DuplicatesViewModel(FileSystemTree tree, IDuplicateFinder finder, ISettingsStore settings, IUiServices ui)
    {
        _tree = tree;
        _finder = finder;
        _settings = settings;
        _ui = ui;
        MinimumSize = MinimumSizes.LastOrDefault(o => o.Size <= settings.Current.MinimumDuplicateSize) ?? MinimumSizes[0];
    }

    public static IReadOnlyList<MinimumSizeOption> MinimumSizes { get; } =
    [
        new("All files", 1),
        new("100 KB and larger", 100 * 1024),
        new("1 MB and larger", 1024 * 1024),
        new("10 MB and larger", 10 * 1024 * 1024),
        new("100 MB and larger", 100 * 1024 * 1024),
    ];

    [ObservableProperty]
    public partial MinimumSizeOption MinimumSize { get; set; }

    /// <summary>Each group as a heading followed by its files.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<object> Rows { get; private set; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsIntroVisible), nameof(IsResultVisible))]
    public partial bool IsSearching { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsIntroVisible), nameof(IsResultVisible), nameof(HasDuplicates), nameof(IsEmpty),
        nameof(SummaryText), nameof(WastedText), nameof(UnreadableText), nameof(HasUnreadable))]
    public partial DuplicateResult? Result { get; private set; }

    /// <summary>Why the last search ended early; empty when it did not.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    public partial string ErrorText { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial double Progress { get; private set; }

    [ObservableProperty]
    public partial string ProgressText { get; private set; } = string.Empty;

    public bool IsIntroVisible => !IsSearching && Result is null;

    public bool IsResultVisible => !IsSearching && Result is not null;

    public bool HasDuplicates => Result is { Groups.Count: > 0 };

    public bool IsEmpty => Result is { Groups.Count: 0 };

    public string WastedText => Result is { } r ? SizeText.Format(r.WastedSize) : string.Empty;

    public string SummaryText => Result is { } r
        ? $"could be freed by keeping one of each: {Texts.Files(r.FileCount)} in {Texts.Count(r.Groups.Count, "group", "groups")}, compared in {Texts.Duration(r.Duration)}"
        : string.Empty;

    public bool HasUnreadable => Result is { Unreadable: > 0 };

    public bool HasError => ErrorText.Length > 0;

    public string UnreadableText => Result is { } r
        ? $"{Texts.Files(r.Unreadable)} could not be read and {(r.Unreadable == 1 ? "is" : "are")} left out"
        : string.Empty;

    partial void OnMinimumSizeChanged(MinimumSizeOption value)
    {
        if (_settings.Current.MinimumDuplicateSize == value.Size) return;
        _settings.Current.MinimumDuplicateSize = value.Size;
        _settings.Save();
    }

    [RelayCommand(IncludeCancelCommand = true)]
    private async Task FindAsync(CancellationToken cancellationToken)
    {
        var progress = new DuplicateProgress();
        ErrorText = string.Empty;
        IsSearching = true;
        try
        {
            var result = await Polling.WaitAsync(
                _finder.FindAsync(_tree, MinimumSize.Size, progress, cancellationToken), () => ShowProgress(progress));
            Rows = await Task.Run(() => CreateRows(result), CancellationToken.None);
            Result = result;
        }
        catch (OperationCanceledException)
        {
            // What was found before stays
        }
        catch (Exception ex)
        {
            // Whatever it was: the window stays, and says so
            ErrorText = $"The search failed: {(ex is AggregateException { InnerException: { } inner } ? inner : ex).Message}";
        }
        finally
        {
            IsSearching = false;
        }
    }

    [RelayCommand]
    private Task ShowInFileManagerAsync(DuplicateFileRowViewModel row) => _ui.ShowInFileManagerAsync(row.Path);

    [RelayCommand]
    private Task CopyPathAsync(DuplicateFileRowViewModel row) => _ui.CopyTextAsync(row.Path);

    public void Dispose() => FindCommand.Cancel();

    private void ShowProgress(DuplicateProgress progress)
    {
        long done = progress.Done, total = progress.Total;
        Progress = total > 0 ? Math.Min(100, 100.0 * done / total) : 0;
        ProgressText = progress.Stage switch
        {
            _ when total == 0 => "Looking for files of the same size",
            DuplicateStage.Sampling => $"Step 1 of 3: comparing the start and end of files of the same size – {Texts.Number(done)} of {Texts.Files(total)}",
            DuplicateStage.Probing => $"Step 2 of 3: comparing parts in the middle of large files – {Texts.Number(done)} of {Texts.Files(total)}",
            _ => $"Step 3 of 3: comparing whole files – {SizeText.Format(done)} of {SizeText.Format(total)}",
        };
    }

    private List<object> CreateRows(DuplicateResult result)
    {
        var rows = new List<object>(result.Groups.Count + result.FileCount);
        foreach (var group in result.Groups)
        {
            rows.Add(new DuplicateGroupRowViewModel(_tree, group));
            foreach (var file in group.Files) rows.Add(new DuplicateFileRowViewModel(_tree, file));
        }
        return rows;
    }
}
