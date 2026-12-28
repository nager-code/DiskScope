using DiskScope.Core.Analysis;
using DiskScope.Core.Analysis.Duplicates;
using DiskScope.Core.Platform;
using DiskScope.Core.Scanning;
using DiskScope.Core.Scanning.Directories;
using DiskScope.Core.Scanning.Ntfs;
using DiskScope.Services;
using DiskScope.ViewModels;

namespace DiskScope;

/// <summary>The one place that knows which class stands behind each interface.</summary>
internal static class CompositionRoot
{
    public static MainWindowViewModel CreateMainWindow(IUiServices ui, IThemeService theme, Action shutdown)
    {
        var settings = new JsonSettingsStore();
        var folderSorter = new FolderSorter();
        var folderColumns = FolderColumns.Load(settings);
        var largestFiles = new LargestFilesFinder();
        var duplicates = new DuplicateFinder(new FileFingerprinter(new SystemFileIdentityReader()), new SystemDriveTraits());
        var elevation = new ElevationService(shutdown);

        // From the fastest to the one that always works
        var scans = new ScanService([
            new MasterFileTableScanner(new WindowsNtfsVolumes()),
            new DirectoryScanner(new ScanBoundary()),
        ]);

        return new MainWindowViewModel(new DriveCatalog(), settings, theme, ui, CreateLocation);

        LocationViewModel CreateLocation(LocationInfo location) => new(location, scans, elevation, CreateResults);

        ResultsViewModel CreateResults(ScanResult result) => new(
            new FolderTreeViewModel(result.Tree, folderSorter, ui, folderColumns),
            new LargestFilesViewModel(result.Tree, largestFiles, ui),
            new DuplicatesViewModel(result.Tree, duplicates, settings, ui));
    }
}
