using DiskScope.Core.Platform;
using DiskScope.Core.Scanning;
using DiskScope.Services;
using DiskScope.ViewModels;

namespace DiskScope.Tests;

public sealed class LocationTests
{
    private const long Gigabyte = 1L << 30;

    private static readonly DriveSummary Drive = new(@"C:\", "Windows", "NTFS", 500 * Gigabyte, 25 * Gigabyte);

    private readonly FakeScans _scans = new();

    private LocationViewModel Create(LocationInfo location, bool faster = false) =>
        new(location, _scans, new FakeElevation { Faster = faster }, Results.Create);

    [Fact]
    public void Describes_a_drive()
    {
        var location = Create(new LocationInfo(Drive.Path, Drive), faster: true);
        Assert.Equal(("Windows (C:)", "NTFS · 25.0 GB free of 500.0 GB", 0.95), (location.Name, location.DetailText, location.UsedShare));
        Assert.True(location.IsLowOnSpace);
        Assert.True(location.CanSpeedUp);
        Assert.Equal("Not scanned yet", location.CardLine);
    }

    [Fact]
    public async Task Scans_and_shows_the_results()
    {
        var location = Create(new LocationInfo("/data/photos/"));
        Assert.Equal("photos", location.Name);

        var scan = location.ScanCommand.ExecuteAsync(null);
        Assert.True(location.IsScanning);
        Assert.False(location.IsIdle);
        _scans.Finish(TestTree.Create(("a/b", 1024), ("c", 0)), unreadable: 1);
        await scan;

        Assert.True(location.HasResults);
        Assert.Equal("2 files · 1.0 KB", location.CardLine);
        Assert.Equal("2 files in 1 folder · 1.0 KB · scanned in 2.3 s", location.SummaryText);
        Assert.Equal("1 folder could not be read", location.UnreadableText);
    }

    [Fact]
    public async Task Failed_and_cancelled_scans_keep_the_results_before()
    {
        var location = Create(new LocationInfo("/data"));
        var scan = location.ScanCommand.ExecuteAsync(null);
        _scans.Finish(TestTree.Create(("a", 1)), method: ScanMethod.MasterFileTable);
        await scan;
        var before = location.Results;
        Assert.EndsWith("from the NTFS file table", location.SummaryText);

        scan = location.ScanCommand.ExecuteAsync(null);
        location.ScanCancelCommand.Execute(null);
        await scan;
        Assert.Same(before, location.Results);
        Assert.False(location.HasError);

        scan = location.ScanCommand.ExecuteAsync(null);
        _scans.Next.SetException(new ScanFailedException("The drive is gone."));
        await scan;
        Assert.Same(before, location.Results);
        Assert.Equal(("The drive is gone.", "Scan failed"), (location.ErrorText, location.CardLine));
    }

    [Fact]
    public async Task Folders_are_added_scanned_remembered_and_removed()
    {
        var settings = new FakeSettings();
        var ui = new FakeUi { FolderToPick = Path.GetFullPath("/data/photos") };
        var main = new MainWindowViewModel(new FakeDrives(Drive), settings, new FakeTheme(), ui, l => Create(l));
        Assert.True(main.SelectedLocation!.IsDrive);

        await main.AddFolderCommand.ExecuteAsync(null);
        Assert.Equal(2, main.Locations.Count);
        Assert.Equal("photos", main.SelectedLocation!.Name);
        Assert.True(main.SelectedLocation.IsScanning);
        Assert.Equal([ui.FolderToPick], settings.Current.Folders);

        await main.AddFolderCommand.ExecuteAsync(null); // Again: no second entry
        Assert.Equal((2, 1), (main.Locations.Count, _scans.Paths.Count));

        main.RemoveFolderCommand.Execute(main.SelectedLocation);
        Assert.Empty(settings.Current.Folders);
        Assert.True(main.SelectedLocation!.IsDrive);
        Assert.True(_scans.Next.Task.IsCanceled);

        main.RemoveFolderCommand.Execute(main.SelectedLocation); // Drives stay
        Assert.Single(main.Locations);
    }

    [Fact]
    public void Theme_is_remembered()
    {
        var settings = new FakeSettings();
        var main = new MainWindowViewModel(new FakeDrives(), settings, new FakeTheme(), new FakeUi(), l => Create(l));
        Assert.Null(main.SelectedLocation);
        main.IsDark = true;
        Assert.True(main.IsDark);
        Assert.Equal(ThemeChoice.Dark, settings.Current.Theme);
    }

    [Fact]
    public void Settings_are_saved_and_survive_damage()
    {
        var file = Path.Combine(Path.GetTempPath(), "diskscope-test-" + Guid.NewGuid().ToString("N"), "settings.json");
        try
        {
            var store = new JsonSettingsStore(file);
            store.Current.Folders.Add("/data");
            store.Current.Theme = ThemeChoice.Light;
            store.Save();
            var loaded = new JsonSettingsStore(file).Current;
            Assert.Equal(["/data"], loaded.Folders);
            Assert.Equal(ThemeChoice.Light, loaded.Theme);

            File.WriteAllText(file, "{ \"Folders\": null }");
            Assert.Empty(new JsonSettingsStore(file).Current.Folders);
            File.WriteAllText(file, "not json");
            Assert.Empty(new JsonSettingsStore(file).Current.Folders);
        }
        finally
        {
            Directory.Delete(Path.GetDirectoryName(file)!, recursive: true);
        }
    }
}
