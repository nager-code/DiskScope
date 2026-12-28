using System.Diagnostics;
using System.Runtime.InteropServices;
using DiskScope.Core.Scanning;
using DiskScope.Core.Scanning.Directories;
using DiskScope.Core.Scanning.Ntfs;
using Microsoft.Win32.SafeHandles;

namespace DiskScope.Core.Tests;

/// <summary>Temporary: finds out what limits reading the file table on Windows.</summary>
public sealed unsafe class VolumeSpeedProbe(ITestOutputHelper output)
{
    private const FileOptions NoBuffering = (FileOptions)0x2000_0000;

    private sealed class Volumes(FileOptions options) : INtfsVolumes
    {
        public bool CanOpen(string path) => true;
        public IVolumeReader Open(string path) => new HandleVolumeReader(OpenVolume(options));
    }

    private static SafeFileHandle OpenVolume(FileOptions options) =>
        File.OpenHandle(@"\\.\C:", FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, options);

    [Fact]
    public void Measure()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows() && Environment.IsPrivilegedProcess, "Needs Windows.");
        using var handle = OpenVolume(FileOptions.None);
        var table = MasterFileTable.Open(new HandleVolumeReader(handle));
        output.WriteLine($"PROBE {table.RecordCount:N0} records of {table.RecordSize}, {table.RecordCount * table.RecordSize >> 20} MB, {Environment.ProcessorCount} cores");

        Read("buffered sync      ", FileOptions.None, 4, 4);
        Read("direct  overlapped ", FileOptions.Asynchronous | NoBuffering, 4, 4);
        Read("direct  overlapped ", FileOptions.Asynchronous | NoBuffering, 16, 1);
        Read("direct  sync       ", NoBuffering, 4, 4);
        Read("buffered sync      ", FileOptions.None, 4, 4);
        Read("buffered overlapped", FileOptions.Asynchronous, 4, 4);
        Scan("scan buffered", new MasterFileTableScanner(new Volumes(FileOptions.None)));
        Scan("scan buffered", new MasterFileTableScanner(new Volumes(FileOptions.None)));
        Scan("scan folders ", new DirectoryScanner(new ScanBoundary()));
    }

    private void Scan(string name, IFileSystemScanner scanner)
    {
        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(120));
        var watch = Stopwatch.StartNew();
        try
        {
            var outcome = scanner.Scan(@"C:\", new ScanProgress(), limit.Token);
            output.WriteLine($"PROBE {name} {watch.Elapsed.TotalSeconds:0.00} s, {outcome.Tree.Files.Length:N0} files, {outcome.Unreadable} unreadable");
        }
        catch (OperationCanceledException)
        {
            output.WriteLine($"PROBE {name} not done after {watch.Elapsed.TotalSeconds:0.00} s");
        }
    }

    private void Read(string name, FileOptions options, int threads, int megabytes)
    {
        using var handle = OpenVolume(options);
        using var plain = OpenVolume(FileOptions.None);
        var table = MasterFileTable.Open(new HandleVolumeReader(plain));
        // Only whole pieces of the first gigabyte, so that every variant reads the same
        var length = megabytes << 20;
        var chunks = Math.Min(table.RecordCount * table.RecordSize, 1L << 30) / length;
        var direct = new MasterFileTableProbe(table, new HandleVolumeReader(handle));
        long next = -1;
        var watch = Stopwatch.StartNew();
        var workers = Enumerable.Range(0, threads).Select(_ => new Thread(() =>
        {
            var memory = NativeMemory.AlignedAlloc((nuint)length, 4096);
            while (Interlocked.Increment(ref next) is var chunk && chunk < chunks) direct.Read(chunk * length, new Span<byte>(memory, length));
            NativeMemory.AlignedFree(memory);
        })).ToList();
        workers.ForEach(w => w.Start());
        workers.ForEach(w => w.Join());
        output.WriteLine($"PROBE read {name} {threads,2} threads x {megabytes} MB: {watch.Elapsed.TotalSeconds:0.00} s, {chunks * megabytes / watch.Elapsed.TotalSeconds:0} MB/s");
    }

    /// <summary>The same pieces of the table through another handle.</summary>
    private sealed class MasterFileTableProbe(MasterFileTable table, IVolumeReader volume)
    {
        public void Read(long position, Span<byte> buffer) => table.ReadThrough(volume, position, buffer);
    }
}
