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
        Assert.Equal((1000, 46, 40 * 300L), (root.TotalFiles, root.TotalFolders, outcome.Tree.ContentSize()));
        Assert.Equal((1000L, 46L), (progress.Files, progress.Folders));
        // What takes the space: the contents where the scan knows no better, otherwise whole blocks and the folders
        if (outcome.Tree.KnowsSizeOnDrive) Assert.InRange(progress.Bytes, 1, root.TotalSize);
        else Assert.Equal((40 * 300L, 40 * 300L), (progress.Bytes, root.TotalSize));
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
        Assert.Equal((3, 1, 5000L), (tree.Folders[0].TotalFiles, tree.Folders[0].TotalFolders, tree.ContentSize()));
        Assert.Equal((0L, 0L), (tree.File("link.bin").Size, tree.File("link.bin").SizeOnDrive));
    }

    // ------------------------------------- What only Linux tells for every file

    [Fact]
    public void Knows_the_space_on_the_drive()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Only Linux tells the space of a file without opening it.");
        using var temp = new TempFolder();
        temp.AddFile("folder/full.bin", 5000);
        using (var holes = File.Create(temp.Path("holes.bin"))) holes.SetLength(50_000_000);

        var tree = TestTrees.Scan(temp.Root);
        Assert.True(tree.KnowsSizeOnDrive);
        Assert.Equal(5000, tree.File("folder/full.bin").Size);
        Assert.InRange(tree.File("folder/full.bin").SizeOnDrive, 5000, 5000 + 64 * 1024); // Whole blocks
        Assert.Equal(50_000_000, tree.File("holes.bin").Size);
        Assert.InRange(tree.File("holes.bin").SizeOnDrive, 0, 1024 * 1024);
        Assert.InRange(tree.Folders[FileSystemTree.Root].TotalSize, 5000, 2 * 1024 * 1024);
    }

    [Fact]
    public void A_file_with_several_names_takes_its_space_once()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Only Linux tells the names of a file without opening it.");
        using var temp = new TempFolder();
        temp.AddFile("deep/down/first name.bin", 100_000);
        temp.AddFile("other.bin", 100_000);
        Link(temp.Path("deep/down/first name.bin"), temp.Path("second name.bin"));
        Link(temp.Path("deep/down/first name.bin"), temp.Path("deep/third name.bin"));

        // The same result every time: the space goes to the name closest to the root
        for (var round = 0; round < 3; round++)
        {
            var tree = TestTrees.Scan(temp.Root);
            var other = tree.File("other.bin").SizeOnDrive;
            Assert.InRange(other, 100_000, 100_000 + 64 * 1024);
            Assert.Equal((other, 0L, 0L), (tree.File("second name.bin").SizeOnDrive, tree.File("deep/third name.bin").SizeOnDrive, tree.File("deep/down/first name.bin").SizeOnDrive));
            Assert.All(new[] { "second name.bin", "deep/third name.bin", "deep/down/first name.bin" }, name => Assert.Equal(100_000, tree.File(name).Size));
            Assert.Equal(4, tree.Folders[FileSystemTree.Root].TotalFiles);
            Assert.InRange(tree.Folders[tree.Folder("deep/down")].TotalSize, 0, 64 * 1024); // Only what the folder itself takes
        }

        static void Link(string file, string link)
        {
            using var process = System.Diagnostics.Process.Start("ln", [file, link]);
            process.WaitForExit();
            Assert.True(File.Exists(link));
        }
    }

    [Fact]
    public void Agrees_with_du()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux() && File.Exists("/usr/bin/du"), "Needs du of Linux.");
        using var temp = new TempFolder();
        var random = new Random(1);
        for (var i = 0; i < 300; i++) temp.AddFile($"folder {i % 7}/sub {i % 3}/file {i}.bin", random.Next(100_000));
        using (var holes = File.Create(temp.Path("holes.bin"))) holes.SetLength(10_000_000);
        using (var link = System.Diagnostics.Process.Start("ln", [temp.Path("folder 1/sub 1/file 1.bin"), temp.Path("hard link.bin")])) link.WaitForExit();
        File.CreateSymbolicLink(temp.Path("link.bin"), temp.Path("holes.bin"));

        var tree = TestTrees.Scan(temp.Root);
        using var du = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("/usr/bin/du", ["-s", "--block-size=1", temp.Root]) { RedirectStandardOutput = true })!;
        var output = du.StandardOutput.ReadToEnd();
        du.WaitForExit();

        // du counts a link with what its own entry takes, which is nothing on most file systems but not on all
        Assert.InRange(long.Parse(output.Split('\t')[0]) - tree.Folders[FileSystemTree.Root].TotalSize, 0, 4096);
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
        Assert.Equal(FolderContent.Link, tree.Folders[tree.Folder("real/junction")].Content);
        Assert.Equal(0, tree.Folders[0].TotalUnread); // Left out on purpose, so nothing is missing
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
        Assert.Equal((FolderContent.Known, FolderContent.OtherDrive), (tree.Folders[tree.Folder("own")].Content, tree.Folders[tree.Folder("mounted")].Content));
    }

    [Fact]
    public void Folders_without_access_are_marked()
    {
        // Windows can lock out administrators as well, other systems cannot
        Assert.SkipWhen(!OperatingSystem.IsWindows() && Environment.IsPrivilegedProcess, "Needs a user without full access.");
        using var temp = new TempFolder();
        temp.AddFile("open/a.bin", 1);
        temp.AddFile("parent/closed/b.bin", 1);
        Directory.CreateDirectory(temp.Path("parent/empty"));
        var closed = temp.Path("parent/closed");
        SetAccess(closed, allowed: false);
        try
        {
            var outcome = new DirectoryScanner(new ScanBoundary()).Scan(temp.Root, new ScanProgress(), Token);
            var tree = outcome.Tree;
            Assert.Equal((1, 1), (outcome.Unreadable, tree.Folders[0].TotalFiles));
            Assert.Equal((FolderContent.NoAccess, 1), Get("parent/closed"));
            Assert.Equal((FolderContent.Known, 1), Get("parent"));
            Assert.Equal((FolderContent.Known, 1), Get(""));
            Assert.Equal((FolderContent.Known, 0), Get("parent/empty"));
            Assert.Equal((FolderContent.Known, 0), Get("open"));
            Assert.Throws<ScanFailedException>(() => new DirectoryScanner(new ScanBoundary()).Scan(closed, new ScanProgress(), Token));

            (FolderContent, int) Get(string path) => (tree.Folders[tree.Folder(path)].Content, tree.Folders[tree.Folder(path)].TotalUnread);
        }
        finally
        {
            SetAccess(closed, allowed: true);
        }
    }

    private static void SetAccess(string folder, bool allowed)
    {
        if (OperatingSystem.IsWindows())
        {
            // S-1-1-0 is everyone, RD the right to list a folder
            using var process = System.Diagnostics.Process.Start("icacls.exe", [folder, allowed ? "/remove:d" : "/deny", allowed ? "*S-1-1-0" : "*S-1-1-0:(RD)"]);
            process.WaitForExit();
            Assert.Equal(0, process.ExitCode);
        }
        else
        {
            File.SetUnixFileMode(folder, allowed ? UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute : UnixFileMode.None);
        }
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
