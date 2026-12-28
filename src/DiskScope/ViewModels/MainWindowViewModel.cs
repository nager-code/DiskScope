using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DiskScope.Core.Platform;
using DiskScope.Services;

namespace DiskScope.ViewModels;

/// <summary>The window: the drives and folders on the left, and the page of the selected one.</summary>
public sealed partial class MainWindowViewModel : ObservableObject
{
    private static readonly StringComparer PathComparer =
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    private readonly IDriveCatalog _drives;
    private readonly ISettingsStore _settings;
    private readonly IThemeService _theme;
    private readonly IUiServices _ui;
    private readonly Func<LocationInfo, LocationViewModel> _createLocation;

    public MainWindowViewModel(IDriveCatalog drives, ISettingsStore settings, IThemeService theme, IUiServices ui,
        Func<LocationInfo, LocationViewModel> createLocation)
    {
        _drives = drives;
        _settings = settings;
        _theme = theme;
        _ui = ui;
        _createLocation = createLocation;

        theme.Apply(settings.Current.Theme);
        theme.Changed += (_, _) => OnPropertyChanged(nameof(IsDark));

        foreach (var drive in drives.GetDrives()) Locations.Add(createLocation(new LocationInfo(drive.Path, drive)));
        foreach (var folder in settings.Current.Folders) Locations.Add(createLocation(new LocationInfo(folder)));
        SelectedLocation = Locations.FirstOrDefault();
    }

    public ObservableCollection<LocationViewModel> Locations { get; } = [];

    [ObservableProperty]
    public partial LocationViewModel? SelectedLocation { get; set; }

    public bool IsDark
    {
        get => _theme.IsDark;
        set
        {
            _settings.Current.Theme = value ? ThemeChoice.Dark : ThemeChoice.Light;
            _settings.Save();
            _theme.Apply(_settings.Current.Theme);
        }
    }

    /// <summary>Selects a drive or folder, adds it to the list if it is new, and scans it.</summary>
    public void OpenAndScan(string path)
    {
        path = Normalize(path);
        var location = Locations.FirstOrDefault(l => PathComparer.Equals(Normalize(l.Path), path));
        if (location is null)
        {
            location = _createLocation(new LocationInfo(path));
            Locations.Add(location);
            _settings.Current.Folders.Add(path);
            _settings.Save();
        }
        SelectedLocation = location;
        if (!location.IsScanning) location.ScanCommand.Execute(null);
    }

    /// <summary>
    /// Looks at the drives again: their free space changes while the app runs, and drives are plugged in and out.
    /// The window asks for this whenever the user comes back to it.
    /// </summary>
    [RelayCommand]
    private async Task RefreshDrivesAsync()
    {
        // Asking a drive that sleeps or does not answer can take seconds
        var drives = await Task.Run(_drives.GetDrives);

        var position = 0;
        foreach (var drive in drives)
        {
            var location = Locations.FirstOrDefault(l => l.IsDrive && PathComparer.Equals(l.Path, drive.Path));
            if (location is null) Locations.Insert(position, _createLocation(new LocationInfo(drive.Path, drive)));
            else location.Update(drive);
            position = Locations.IndexOf(location ?? Locations[position]) + 1;
        }

        // A drive that is gone leaves the list, unless it still has something to show
        foreach (var gone in Locations.Where(l => l.IsDrive && l.IsIdle && !drives.Any(d => PathComparer.Equals(d.Path, l.Path))).ToList())
        {
            var wasSelected = SelectedLocation == gone;
            Locations.Remove(gone);
            gone.Dispose();
            if (wasSelected) SelectedLocation = Locations.FirstOrDefault();
        }
        SelectedLocation ??= Locations.FirstOrDefault();
    }

    [RelayCommand]
    private async Task AddFolderAsync()
    {
        if (await _ui.PickFolderAsync("Choose a folder to scan") is { } folder) OpenAndScan(folder);
    }

    /// <summary>Takes a folder out of the list. The folder itself is not touched.</summary>
    [RelayCommand]
    private void RemoveFolder(LocationViewModel location)
    {
        if (location.IsDrive) return;
        var index = Locations.IndexOf(location);
        if (index < 0) return;

        var wasSelected = SelectedLocation == location;
        Locations.RemoveAt(index);
        location.Dispose();
        _settings.Current.Folders.RemoveAll(f => PathComparer.Equals(f, location.Path));
        _settings.Save();
        if (wasSelected) SelectedLocation = Locations.Count > 0 ? Locations[Math.Min(index, Locations.Count - 1)] : null;
    }

    private static string Normalize(string path) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
}
