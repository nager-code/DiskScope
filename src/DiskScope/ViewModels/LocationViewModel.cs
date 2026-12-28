using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DiskScope.Core;
using DiskScope.Core.Model;
using DiskScope.Core.Platform;
using DiskScope.Core.Scanning;
using DiskScope.Services;

namespace DiskScope.ViewModels;

/// <summary>A drive or folder in the list, its scan and what the scan found.</summary>
public sealed partial class LocationViewModel : ObservableObject, IDisposable
{
    private const double LowSpaceShare = 0.9;

    private LocationInfo _location;
    private readonly IScanService _scans;
    private readonly IElevationService _elevation;
    private readonly Func<ScanResult, ResultsViewModel> _createResults;
    private string? _cardSummary;

    public LocationViewModel(LocationInfo location, IScanService scans, IElevationService elevation, Func<ScanResult, ResultsViewModel> createResults)
    {
        _location = location;
        _scans = scans;
        _elevation = elevation;
        _createResults = createResults;
        CanSpeedUp = elevation.WouldSpeedUp(location.Path);
    }

    // ------------------------------------------------------------ The place

    public string Path => _location.Path;

    public bool IsDrive => _location.Drive is not null;

    public bool IsFolder => !IsDrive;

    public string Name
    {
        get
        {
            if (_location.Drive is { } drive)
            {
                var path = Path.TrimEnd('\\'); // C: instead of C:\
                return drive.Label.Length > 0 ? $"{drive.Label} ({path})" : path;
            }
            var name = System.IO.Path.GetFileName(System.IO.Path.TrimEndingDirectorySeparator(Path));
            return name.Length > 0 ? name : Path;
        }
    }

    public string DetailText => _location.Drive is { } drive
        ? $"{drive.Format} · {SizeText.Format(drive.FreeSize)} free of {SizeText.Format(drive.TotalSize)}"
        : Path;

    public double UsedShare => _location.Drive is { } drive ? (double)drive.UsedSize / drive.TotalSize : 0;

    public bool IsLowOnSpace => UsedShare >= LowSpaceShare;

    /// <summary>Takes over what a drive says about itself now: its free space changes, and so can its name.</summary>
    public void Update(DriveSummary drive)
    {
        if (_location.Drive == drive) return;
        _location = _location with { Drive = drive };
        OnPropertyChanged(nameof(Name));
        OnPropertyChanged(nameof(DetailText));
        OnPropertyChanged(nameof(UsedShare));
        OnPropertyChanged(nameof(IsLowOnSpace));
    }

    // ------------------------------------------------------------- The scan

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsIdle), nameof(HasResults), nameof(CardLine))]
    public partial bool IsScanning { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsIdle), nameof(HasResults), nameof(CardLine))]
    public partial ResultsViewModel? Results { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CardLine), nameof(HasError))]
    public partial string ErrorText { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial string SummaryText { get; private set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasUnreadable))]
    public partial string UnreadableText { get; private set; } = string.Empty;

    /// <summary>Why the scan took the slow way although the fast one was tried; empty when it did not.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasFallback))]
    public partial string FallbackText { get; private set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CardLine))]
    public partial string ProgressFiles { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial string ProgressDetail { get; private set; } = string.Empty;

    [ObservableProperty]
    public partial double Progress { get; private set; }

    [ObservableProperty]
    public partial bool IsProgressUnknown { get; private set; }

    /// <summary>Whether administrator rights would make the scan of this drive faster.</summary>
    [ObservableProperty]
    public partial bool CanSpeedUp { get; private set; }

    public bool IsIdle => !IsScanning && Results is null;

    public bool HasResults => !IsScanning && Results is not null;

    public bool HasError => ErrorText.Length > 0;

    public bool HasUnreadable => UnreadableText.Length > 0;

    public bool HasFallback => FallbackText.Length > 0;

    public string CardLine => IsScanning ? $"Scanning … {ProgressFiles}"
        : HasError ? "Scan failed"
        : _cardSummary ?? "Not scanned yet";

    [RelayCommand(IncludeCancelCommand = true)]
    private async Task ScanAsync(CancellationToken cancellationToken)
    {
        var progress = new ScanProgress();
        ErrorText = string.Empty;
        IsScanning = true;
        try
        {
            var result = await Polling.WaitAsync(_scans.ScanAsync(Path, progress, cancellationToken), () => ShowProgress(progress));
            Results?.Dispose();
            ShowSummary(result);
            Results = _createResults(result);
        }
        catch (OperationCanceledException)
        {
            // The results of the scan before stay
        }
        catch (ScanFailedException ex)
        {
            ErrorText = ex.Message;
        }
        catch (Exception ex)
        {
            // Whatever it was: the window stays, and says so
            ErrorText = $"The scan failed: {ex.Message}";
        }
        finally
        {
            IsScanning = false;
        }
    }

    [RelayCommand]
    private void RestartAsAdministrator() => _elevation.RestartAsAdministrator(Path);

    public void Dispose()
    {
        ScanCommand.Cancel();
        Results?.Dispose();
    }

    private void ShowProgress(ScanProgress progress)
    {
        ProgressFiles = Texts.Files(progress.Files);
        ProgressDetail = $"{Texts.Folders(progress.Folders)} · {SizeText.Format(progress.Bytes)}";

        // The size of all files is about the used space of the drive, but can be more (hard links) or less
        var share = progress.Fraction ?? (_location.Drive is { UsedSize: > 0 } drive ? (double)progress.Bytes / drive.UsedSize : null);
        IsProgressUnknown = share is null;
        Progress = Math.Clamp((share ?? 0) * 100, 0, 99);
    }

    private void ShowSummary(ScanResult result)
    {
        ref readonly var root = ref result.Tree.Folders[FileSystemTree.Root];
        _cardSummary = $"{Texts.Files(root.TotalFiles)} · {SizeText.Format(root.TotalSize)}";
        var method = result.Method == ScanMethod.MasterFileTable ? " from the NTFS file table" : string.Empty;
        // Otherwise it is the size of the contents, which the drive may store in less space
        var onDrive = result.Tree.KnowsSizeOnDrive ? " on the drive" : string.Empty;
        SummaryText = $"{Texts.Files(root.TotalFiles)} in {Texts.Folders(root.TotalFolders)} · {SizeText.Format(root.TotalSize)}{onDrive}"
                      + $" · scanned in {Texts.Duration(result.Duration)}{method}";
        UnreadableText = result.Unreadable switch
        {
            0 => string.Empty,
            _ when result.Method == ScanMethod.MasterFileTable => $"{Texts.Count(result.Unreadable, "entry", "entries")} could not be read",
            _ => $"{Texts.Folders(result.Unreadable)} could not be read",
        };
        FallbackText = result.FasterWayFailed is { } reason
            ? $"{reason} The folders were read one after the other instead, which takes longer and leaves out those you have no access to."
            : string.Empty;
    }
}
