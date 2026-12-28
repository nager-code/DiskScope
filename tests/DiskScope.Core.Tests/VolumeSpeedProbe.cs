using System.Diagnostics;
using DiskScope.Core.Scanning;
using DiskScope.Core.Scanning.Ntfs;

namespace DiskScope.Core.Tests;

/// <summary>Temporary: compares ways to read the file table, each on a fresh machine.</summary>
public sealed class VolumeSpeedProbe(ITestOutputHelper output)
{
    private sealed class Buffered(FileOptions options) : INtfsVolumes
    {
        public bool CanOpen(string path) => true;
        public IVolumeReader Open(string path) =>
            new HandleVolumeReader(File.OpenHandle(@"\\.\C:", FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, options));
    }

    [Fact]
    public void Measure()
    {
        var variant = Environment.GetEnvironmentVariable("PROBE");
        Assert.SkipWhen(variant is null, "Only for the probe.");
        INtfsVolumes volumes = variant switch
        {
            "sync" => new Buffered(FileOptions.None),
            "overlapped" => new Buffered(FileOptions.Asynchronous),
            _ => new WindowsNtfsVolumes(),
        };
        for (var i = 0; i < 3; i++)
        {
            var progress = new ScanProgress();
            var watch = Stopwatch.StartNew();
            var outcome = new MasterFileTableScanner(volumes).Scan(@"C:\", progress, CancellationToken.None);
            output.WriteLine($"PROBE {variant} run {i}: {watch.Elapsed.TotalSeconds:0.00} s, {outcome.Tree.Files.Length:N0} files");
        }
    }
}
