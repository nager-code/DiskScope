using DiskScope.Core.Platform;
using DiskScope.Core.Scanning;
using DiskScope.Core.Scanning.Ntfs;

namespace DiskScope.Core.Tests;

/// <summary>
/// Reads the Master File Table of a real drive. Runs on Windows as administrator, as in CI. The other tests wait, as
/// they would use the same drive and make the time in the output meaningless.
/// </summary>
[Collection(nameof(WindowsVolumeTests))]
[CollectionDefinition(nameof(WindowsVolumeTests), DisableParallelization = true)]
public sealed class WindowsVolumeTests(ITestOutputHelper output)
{
    [Fact]
    public async Task Both_ways_to_scan_find_the_same_on_a_real_drive()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Needs Windows.");
        Assert.SkipUnless(Environment.IsPrivilegedProcess, "Needs administrator rights.");
        var drive = Path.GetPathRoot(Environment.SystemDirectory)!;
        Assert.True(WindowsNtfsVolumes.IsNtfsDrive(drive));

        using var temp = new TempFolder(drive);
        for (var i = 0; i < 300; i++) temp.AddFile($"folder {i % 10}/Übung {i}.bin", i * 37);
        Directory.CreateDirectory(temp.Path("empty"));
        temp.AddFile("changed.bin", 10);
        temp.AddFile("changed.bin", 100_000);
        temp.AddFile("deleted.bin", 10);
        File.Delete(temp.Path("deleted.bin"));
        using (var process = System.Diagnostics.Process.Start("cmd.exe", $"/c mklink /H \"{temp.Path("hard link.bin")}\" \"{temp.Path("changed.bin")}\"")) process.WaitForExit();
        using (var process = System.Diagnostics.Process.Start("cmd.exe", $"/c mklink /J \"{temp.Path("junction")}\" \"{temp.Path("empty")}\"")) process.WaitForExit();
        Flush(drive);

        var service = new ScanService([new MasterFileTableScanner(new WindowsNtfsVolumes())]);
        var result = await service.ScanAsync(drive, new ScanProgress(), TestContext.Current.CancellationToken);
        output.WriteLine($"{result.Tree.Files.Length:N0} files and {result.Tree.Folders.Length:N0} folders on {drive} in {result.Duration.TotalSeconds:0.00} s, {result.Unreadable} unreadable");

        var folder = result.Tree.Folder(Path.GetFileName(temp.Root));
        var expected = TestTrees.Scan(temp.Root).Describe();
        Directory.Delete(temp.Path("junction")); // Deleting the folder around it would fail
        Assert.Contains(expected, line => line.StartsWith(@"\junction:") && line.EndsWith("Link"));
        Assert.Equal(expected, result.Tree.Describe(folder));

        // The file table also knows the space on the drive: whole clusters, and once for a file with two names
        Assert.True(result.Tree.KnowsSizeOnDrive);
        var names = new[] { "changed.bin", "hard link.bin" }.Select(name => result.Tree.File($"{Path.GetFileName(temp.Root)}/{name}")).ToArray();
        Assert.All(names, name => Assert.Equal(100_000, name.Size));
        var space = names.Select(name => name.SizeOnDrive).Order().ToArray();
        Assert.Equal(0, space[0]);
        Assert.InRange(space[1], 100_000, 100_000 + 64 * 1024);
        var total = new DriveInfo(drive);
        output.WriteLine($"{result.Tree.Folders[0].TotalSize:N0} bytes found, {total.TotalSize - total.TotalFreeSpace:N0} bytes used says Windows");
        Assert.InRange(result.Tree.Folders[0].TotalSize, (total.TotalSize - total.TotalFreeSpace) / 2, total.TotalSize);
    }

    [Fact]
    public void Tells_the_kind_of_a_drive_without_special_rights()
    {
        // What the answer is depends on the computer; that there is one, and for nonsense too, does not
        var traits = new SystemDriveTraits();
        output.WriteLine($"{Path.GetTempPath()} is on a drive with a moving head: {traits.HasSeekPenalty(Path.GetTempPath())}");
        Assert.False(traits.HasSeekPenalty(OperatingSystem.IsWindows() ? @"\\server\share\folder" : "/no such folder"));
        Assert.False(traits.HasSeekPenalty(OperatingSystem.IsWindows() ? @"\\?\Volume{nonsense}\" : "/proc"));
    }

    /// <summary>Windows keeps changes in memory for a few seconds before it writes them to the drive.</summary>
    private static void Flush(string drive)
    {
        using var volume = File.OpenHandle($@"\\.\{drive[0]}:", FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite);
        RandomAccess.FlushToDisk(volume);
    }

    [Theory]
    [InlineData(@"C:\folder", @"\\?\C:\folder")]
    [InlineData(@"\\server\share\folder", @"\\?\UNC\server\share\folder")]
    [InlineData(@"\\?\C:\folder", @"\\?\C:\folder")]
    public void Long_paths_get_a_prefix(string path, string expected) => Assert.Equal(expected, Kernel32.ToExtendedPath(path));

    [Theory]
    [InlineData(@"C:\Windows")]
    [InlineData(@"\\server\share")]
    [InlineData("/")]
    public void Only_the_root_of_a_drive_has_a_file_table(string path) => Assert.False(WindowsNtfsVolumes.IsNtfsDrive(path));
}
