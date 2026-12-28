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
        Assert.False(location.HasFallback);
    }

    [Fact]
    public async Task Says_when_the_size_is_the_space_on_the_drive()
    {
        var location = Create(new LocationInfo("/data"));
        var scan = location.ScanCommand.ExecuteAsync(null);
        _scans.Finish(DriveTree.Create(("compressed.bin", 1 << 20, 2048)));
        await scan;
        Assert.Equal("1 file in 0 folders · 2.0 KB on the drive · scanned in 2.3 s", location.SummaryText);
    }

    [Fact]
    public async Task Says_why_the_faster_way_was_not_taken()
    {
        var location = Create(new LocationInfo(Drive.Path, Drive));
        var scan = location.ScanCommand.ExecuteAsync(null);
        _scans.Finish(TestTree.Create(("a", 1)), fasterWayFailed: "The file table of C:\\ cannot be read: it is damaged.");
        await scan;
        Assert.True(location.HasFallback);
        Assert.StartsWith("The file table of C:\\ cannot be read: it is damaged. The folders were read one after the other instead", location.FallbackText);

        // The next scan starts without it
        scan = location.ScanCommand.ExecuteAsync(null);
        _scans.Finish(TestTree.Create(("a", 1)));
        await scan;
        Assert.False(location.HasFallback);
    }

    /// <summary>A mistake in the app must not take the window with it.</summary>
    [Fact]
    public async Task A_scan_that_fails_in_a_way_nobody_expected_is_a_failed_scan()
    {
        var location = Create(new LocationInfo("/data"));
        var scan = location.ScanCommand.ExecuteAsync(null);
        _scans.Next.SetException(new InvalidOperationException("Something nobody thought of."));
        await scan;
        Assert.Equal(("The scan failed: Something nobody thought of.", "Scan failed"), (location.ErrorText, location.CardLine));
        Assert.False(location.IsScanning);
    }

    [Fact]
    public async Task Drives_are_looked_at_again()
    {
        var other = new DriveSummary(@"D:\", "Data", "NTFS", 100 * Gigabyte, 50 * Gigabyte);
        var drives = new FakeDrives(Drive, other);
        var settings = new FakeSettings();
        settings.Current.Folders.Add(Path.GetFullPath("/data/photos"));
        var main = new MainWindowViewModel(drives, settings, new FakeTheme(), new FakeUi(), l => Create(l));
        var windows = main.Locations[0];
        main.SelectedLocation = main.Locations[1];

        // Space was freed, a drive was plugged in, and another one is gone
        drives.Drives[0] = Drive with { FreeSize = 400 * Gigabyte };
        drives.Drives[1] = new DriveSummary(@"E:\", "Stick", "exFAT", 10 * Gigabyte, 5 * Gigabyte);
        var changed = new List<string?>();
        windows.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
        await main.RefreshDrivesCommand.ExecuteAsync(null);

        Assert.Same(windows, main.Locations[0]);
        Assert.Equal(("NTFS · 400.0 GB free of 500.0 GB", false), (windows.DetailText, windows.IsLowOnSpace));
        Assert.Contains(nameof(LocationViewModel.UsedShare), changed);
        Assert.Equal(["Windows (C:)", "Stick (E:)", "photos"], main.Locations.Select(l => l.Name));
        Assert.Same(windows, main.SelectedLocation); // The one that was selected is gone

        // Nothing has changed: nothing is told
        changed.Clear();
        await main.RefreshDrivesCommand.ExecuteAsync(null);
        Assert.Empty(changed);
        Assert.Equal(3, main.Locations.Count);
    }

    [Fact]
    public async Task A_drive_that_is_gone_keeps_its_results()
    {
        var drives = new FakeDrives(Drive);
        var main = new MainWindowViewModel(drives, new FakeSettings(), new FakeTheme(), new FakeUi(), l => Create(l));
        var scan = main.Locations[0].ScanCommand.ExecuteAsync(null);
        drives.Drives.Clear();
        await main.RefreshDrivesCommand.ExecuteAsync(null);
        Assert.Single(main.Locations); // Still scanning

        _scans.Finish(TestTree.Create(("a", 1)));
        await scan;
        await main.RefreshDrivesCommand.ExecuteAsync(null);
        Assert.True(Assert.Single(main.Locations).HasResults);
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
