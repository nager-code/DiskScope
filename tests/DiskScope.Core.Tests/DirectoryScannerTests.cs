using DiskScope.Core.Model;
using DiskScope.Core.Scanning;
using DiskScope.Core.Scanning.Directories;

namespace DiskScope.Core.Tests;

public sealed class DirectoryScannerTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public void Finds_all_files_and_folders()
    {
        using var temp = new TempFolder();
        for (var folder = 0; folder < 40; folder++)
        {
            for (var file = 0; file < 25; file++) temp.AddFile($"level {folder % 5}/folder {folder}/file {file}.bin", file);
        }
        Directory.CreateDirectory(temp.Path("empty"));

        var progress = new ScanProgress();
        var outcome = new DirectoryScanner(new ScanBoundary()).Scan(temp.Root, progress, Token);

        var root = outcome.Tree.Folders[FileSystemTree.Root];
        Assert.Equal((1000, 46, 40 * 300L), (root.TotalFiles, root.TotalFolders, root.TotalSize));
        Assert.Equal((1000L, 46L, 40 * 300L), (progress.Files, progress.Folders, progress.Bytes));
        Assert.Equal(0, outcome.Unreadable);
        var expected = Directory.GetFiles(temp.Root, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal);
        Assert.Equal(expected, Enumerable.Range(0, 1000).Select(outcome.Tree.GetFilePath).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void Hidden_files_count_and_times_are_kept()
    {
        using var temp = new TempFolder();
        var path = temp.AddFile(".hidden", 3);
        File.SetAttributes(path, File.GetAttributes(path) | FileAttributes.Hidden);
        var time = new DateTime(2024, 2, 29, 12, 34, 56, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(path, time);

        var file = TestTrees.Scan(temp.Root).File(".hidden");
        Assert.Equal((3L, time.Ticks), (file.Size, file.LastWriteTicks));
    }

    [Fact]
    public void Links_are_not_followed()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Creating symbolic links needs special rights on Windows.");
        using var temp = new TempFolder();
        temp.AddFile("real/file.bin", 5000);
        Directory.CreateSymbolicLink(temp.Path("real/circle"), temp.Root);
        File.CreateSymbolicLink(temp.Path("link.bin"), temp.Path("real/file.bin"));

        var tree = TestTrees.Scan(temp.Root);
        Assert.Equal((3, 1, 5000L), (tree.Folders[0].TotalFiles, tree.Folders[0].TotalFolders, tree.Folders[0].TotalSize));
    }

    [Fact]
    public void Junctions_are_not_followed()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Junctions only exist on Windows.");
        using var temp = new TempFolder();
        temp.AddFile("real/file.bin", 5000);
        using (var process = System.Diagnostics.Process.Start("cmd.exe", $"/c mklink /J \"{temp.Path("real\\junction")}\" \"{temp.Root}\"")) process.WaitForExit();
        Assert.True(Directory.Exists(temp.Path("real/junction/real")));

        var tree = TestTrees.Scan(temp.Root);
        Directory.Delete(temp.Path("real/junction"));
        Assert.Equal((1, 2, 5000L), (tree.Folders[0].TotalFiles, tree.Folders[0].TotalFolders, tree.Folders[0].TotalSize));
    }

    [Fact]
    public void Stops_at_folders_that_belong_to_another_drive()
    {
        using var temp = new TempFolder();
        temp.AddFile("own/a.bin", 1);
        temp.AddFile("mounted/b.bin", 1);

        var scanner = new DirectoryScanner(new FakeBoundary(temp.Path("mounted")));
        var tree = scanner.Scan(temp.Root, new ScanProgress(), Token).Tree;
        Assert.Equal((1, 2), (tree.Folders[0].TotalFiles, tree.Folders[0].TotalFolders));
    }

    [Fact]
    public void Folders_without_access_are_counted()
    {
        Assert.SkipWhen(OperatingSystem.IsWindows() || Environment.IsPrivilegedProcess, "Needs a user without full access.");
        using var temp = new TempFolder();
        temp.AddFile("open/a.bin", 1);
        temp.AddFile("closed/b.bin", 1);
#pragma warning disable CA1416 // Skipped on Windows
        File.SetUnixFileMode(temp.Path("closed"), UnixFileMode.None);
        try
        {
            var outcome = new DirectoryScanner(new ScanBoundary()).Scan(temp.Root, new ScanProgress(), Token);
            Assert.Equal((1, 1), (outcome.Unreadable, outcome.Tree.Folders[0].TotalFiles));
            Assert.Throws<ScanFailedException>(() => new DirectoryScanner(new ScanBoundary()).Scan(temp.Path("closed"), new ScanProgress(), Token));
        }
        finally
        {
            File.SetUnixFileMode(temp.Path("closed"), UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }
#pragma warning restore CA1416
    }

    [Fact]
    public void Missing_folder_and_cancellation_are_reported()
    {
        using var temp = new TempFolder();
        var scanner = new DirectoryScanner(new ScanBoundary());
        Assert.Throws<ScanFailedException>(() => scanner.Scan(temp.Path("missing"), new ScanProgress(), Token));
        Assert.ThrowsAny<OperationCanceledException>(() => scanner.Scan(temp.Root, new ScanProgress(), new CancellationToken(true)));
    }

    private sealed class FakeBoundary(string foreignFolder) : IScanBoundary
    {
        public IReadOnlySet<string> GetForeignFolders(string root) => new HashSet<string> { foreignFolder };

        public bool IsLink(string folder) => true;
    }
}
