namespace DiskScope.Services;

/// <summary>What the view models need from the window and the desktop.</summary>
public interface IUiServices
{
    Task<string?> PickFolderAsync(string title);

    /// <summary>Shows a file or folder in the file manager. Never opens the file itself.</summary>
    Task ShowInFileManagerAsync(string path);

    Task CopyTextAsync(string text);
}
