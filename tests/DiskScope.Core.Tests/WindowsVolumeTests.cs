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
