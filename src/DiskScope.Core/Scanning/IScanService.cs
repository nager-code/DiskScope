namespace DiskScope.Core.Scanning;

public interface IScanService
{
    /// <summary>Scans a folder or drive in the background, in the fastest way that works for it.</summary>
    /// <exception cref="ScanFailedException">The path cannot be read, or the scan failed for any other reason.</exception>
    Task<ScanResult> ScanAsync(string path, ScanProgress progress, CancellationToken cancellationToken);
}
