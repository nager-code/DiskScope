using DiskScope.Core.Analysis;
using DiskScope.Core.Analysis.Duplicates;
using DiskScope.Core.Model;
using DiskScope.Core.Platform;
using DiskScope.Core.Scanning;
using DiskScope.Services;
using DiskScope.ViewModels;

namespace DiskScope.Tests;

internal static class TestTree
{
    /// <summary>A tree from paths such as "Documents/note.txt" and their sizes.</summary>
    public static FileSystemTree Create(params (string Path, long Size)[] files)
    {
        var builder = new FileSystemTreeBuilder("/", 0);
        var buffer = builder.CreateBuffer();
        var ids = new Dictionary<string, int> { [""] = 0 };
        foreach (var (path, size) in files)
        {
            var parts = path.Split('/');
            var folder = "";
            foreach (var part in parts[..^1])
            {
                var parent = ids[folder];
                folder += "/" + part;
                if (ids.TryAdd(folder, ids.Count)) buffer.AddFolder(ids[folder], parent, buffer.StoreName(part), 0);
            }
            buffer.AddFile(ids[folder], buffer.StoreName(parts[^1]), size, 0);
        }
        return builder.Build(CancellationToken.None);
    }
}

internal sealed class FakeUi : IUiServices
{
    public string? FolderToPick { get; set; }
    public List<string> Shown { get; } = [];
    public List<string> Copied { get; } = [];

    public Task<string?> PickFolderAsync(string title) => Task.FromResult(FolderToPick);

    public Task ShowInFileManagerAsync(string path)
    {
        Shown.Add(path);
        return Task.CompletedTask;
    }

    public Task CopyTextAsync(string text)
    {
        Copied.Add(text);
        return Task.CompletedTask;
    }
}

internal sealed class FakeSettings : ISettingsStore
{
    public AppSettings Current { get; } = new();
    public int Saves { get; private set; }

    public void Save() => Saves++;
}

internal sealed class FakeTheme : IThemeService
{
    public bool IsDark { get; private set; }
    public event EventHandler? Changed;

    public void Apply(ThemeChoice theme)
    {
        IsDark = theme == ThemeChoice.Dark;
        Changed?.Invoke(this, EventArgs.Empty);
    }
}

internal sealed class FakeDrives(params DriveSummary[] drives) : IDriveCatalog
{
    public IReadOnlyList<DriveSummary> GetDrives() => drives;
}

internal sealed class FakeElevation : IElevationService
{
    public bool Faster { get; init; }
    public string? RestartedFor { get; private set; }

    public bool WouldSpeedUp(string path) => Faster;

    public bool RestartAsAdministrator(string path)
    {
        RestartedFor = path;
        return true;
    }
}

/// <summary>Scans and searches that end when the test says so.</summary>
internal sealed class FakeScans : IScanService
{
    public TaskCompletionSource<ScanResult> Next { get; private set; } = new();
    public List<string> Paths { get; } = [];

    public Task<ScanResult> ScanAsync(string path, ScanProgress progress, CancellationToken cancellationToken)
    {
        Paths.Add(path);
        Next = new TaskCompletionSource<ScanResult>();
        cancellationToken.Register(() => Next.TrySetCanceled(cancellationToken));
        return Next.Task;
    }

    public void Finish(FileSystemTree tree, int unreadable = 0, ScanMethod method = ScanMethod.Folders) =>
        Next.SetResult(new ScanResult(tree, method, unreadable, TimeSpan.FromSeconds(2.34)));
}

internal sealed class FakeDuplicates : IDuplicateFinder
{
    public TaskCompletionSource<DuplicateResult> Next { get; private set; } = new();
    public long MinimumSize { get; private set; }

    public Task<DuplicateResult> FindAsync(FileSystemTree tree, long minimumSize, DuplicateProgress progress, CancellationToken cancellationToken)
    {
        MinimumSize = minimumSize;
        Next = new TaskCompletionSource<DuplicateResult>();
        cancellationToken.Register(() => Next.TrySetCanceled(cancellationToken));
        return Next.Task;
    }
}

internal static class Results
{
    public static ResultsViewModel Create(ScanResult result) => new(
        new FolderTreeViewModel(result.Tree, new FolderSorter(), new FakeUi()),
        new LargestFilesViewModel(result.Tree, new LargestFilesFinder(), new FakeUi()),
        new DuplicatesViewModel(result.Tree, new FakeDuplicates(), new FakeSettings(), new FakeUi()));
}
