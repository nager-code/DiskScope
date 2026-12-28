using System.ComponentModel;
using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Platform.Storage;

namespace DiskScope.Services;

public sealed class TopLevelUiServices(TopLevel topLevel) : IUiServices
{
    public async Task<string?> PickFolderAsync(string title)
    {
        var result = await topLevel.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = title, AllowMultiple = false });
        return result.Count > 0 ? result[0].TryGetLocalPath() : null;
    }

    public async Task ShowInFileManagerAsync(string path)
    {
        if (Directory.Exists(path))
        {
            await topLevel.Launcher.LaunchDirectoryInfoAsync(new DirectoryInfo(path));
        }
        else if (File.Exists(path) && !TrySelectFile(path) && Path.GetDirectoryName(path) is { } folder)
        {
            await topLevel.Launcher.LaunchDirectoryInfoAsync(new DirectoryInfo(folder));
        }
    }

    public async Task CopyTextAsync(string text)
    {
        if (topLevel.Clipboard is { } clipboard) await clipboard.SetTextAsync(text);
    }

    /// <summary>Opens the folder of a file with the file selected, where the file manager can do that.</summary>
    private static bool TrySelectFile(string path)
    {
        try
        {
            if (OperatingSystem.IsWindows())
            {
                // Explorer reads its own syntax, so no ArgumentList. A path on Windows cannot contain quotes.
                using var explorer = Process.Start("explorer.exe", $"/select,\"{path}\"");
                return true;
            }
            if (OperatingSystem.IsMacOS())
            {
                using var finder = Process.Start("open", ["-R", path]);
                return true;
            }
        }
        catch (Win32Exception)
        {
            // Not available: the folder is opened instead
        }
        return false;
    }
}
