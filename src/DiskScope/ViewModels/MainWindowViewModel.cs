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

    private readonly ISettingsStore _settings;
    private readonly IThemeService _theme;
    private readonly IUiServices _ui;
    private readonly Func<LocationInfo, LocationViewModel> _createLocation;

    public MainWindowViewModel(IDriveCatalog drives, ISettingsStore settings, IThemeService theme, IUiServices ui,
        Func<LocationInfo, LocationViewModel> createLocation)
    {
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
