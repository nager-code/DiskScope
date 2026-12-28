using System.Diagnostics;

namespace DiskScope.Core.Scanning;

/// <param name="scanners">The scanners from the fastest to the one that always works.</param>
public sealed class ScanService(IReadOnlyList<IFileSystemScanner> scanners) : IScanService
{
    public Task<ScanResult> ScanAsync(string path, ScanProgress progress, CancellationToken cancellationToken) =>
        Task.Run(() => Scan(Path.GetFullPath(path), progress, cancellationToken), cancellationToken);

    private ScanResult Scan(string path, ScanProgress progress, CancellationToken cancellationToken)
    {
        var watch = Stopwatch.StartNew();
        ScanFailedException? failure = null;
        foreach (var scanner in scanners)
        {
            if (!scanner.CanScan(path)) continue;
            try
            {
                progress.Reset();
                var outcome = scanner.Scan(path, progress, cancellationToken);
                return new ScanResult(outcome.Tree, scanner.Method, outcome.Unreadable, watch.Elapsed);
            }
            catch (ScanFailedException ex)
            {
                // The next one may be slower, but able to
                failure = ex;
            }
        }
        throw failure ?? new ScanFailedException($"{path} cannot be scanned.");
    }
}
