using System.Diagnostics;

namespace DiskScope.Core.Scanning;

/// <param name="scanners">The scanners from the fastest to the one that always works.</param>
public sealed class ScanService(IReadOnlyList<IFileSystemScanner> scanners) : IScanService
{
    public Task<ScanResult> ScanAsync(string path, ScanProgress progress, CancellationToken cancellationToken) =>
        Task.Run(() => Scan(path, progress, cancellationToken), cancellationToken);

    private ScanResult Scan(string path, ScanProgress progress, CancellationToken cancellationToken)
    {
        var watch = Stopwatch.StartNew();
        try
        {
            path = Path.GetFullPath(path);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or IOException)
        {
            throw new ScanFailedException($"{path} is not a path that can be scanned.", ex);
        }

        ScanFailedException? failure = null;
        string? fasterWayFailed = null;
        foreach (var scanner in scanners)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!scanner.CanScan(path)) continue;
            try
            {
                progress.Reset();
                var outcome = scanner.Scan(path, progress, cancellationToken);
                // The scan leaves large arrays behind. Without this, the app keeps their memory for as long as it runs.
                GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
                return new ScanResult(outcome.Tree, scanner.Method, outcome.Unreadable, watch.Elapsed, fasterWayFailed);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // The next one may be slower, but able to. A mistake in a scanner, or too little memory for it, is
                // a failed scan as well: it must not end the app.
                failure = ex as ScanFailedException ?? new ScanFailedException($"The scan of {path} failed: {Cause(ex).Message}", ex);
                fasterWayFailed ??= failure.Message;
            }
        }
        throw failure ?? new ScanFailedException($"{path} cannot be scanned.");
    }

    /// <summary>What went wrong in a thread of a scan, without the wrappers around it.</summary>
    private static Exception Cause(Exception ex)
    {
        while (ex is AggregateException { InnerException: { } inner }) ex = inner;
        return ex;
    }
}
