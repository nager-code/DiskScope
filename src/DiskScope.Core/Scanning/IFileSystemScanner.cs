namespace DiskScope.Core.Scanning;

/// <summary>
/// One way of finding all files and folders below a path. New ways (another file system, a network protocol) are new
/// implementations; <see cref="ScanService"/> picks the first one that can do it.
/// </summary>
public interface IFileSystemScanner
{
    ScanMethod Method { get; }

    /// <summary>Whether this scanner can read the path, with the rights the app has.</summary>
    bool CanScan(string path);

    /// <summary>Reads everything below the path. Blocks until it is done; <see cref="ScanService"/> runs it in the background.</summary>
    /// <exception cref="ScanFailedException">The path cannot be read this way.</exception>
    ScanOutcome Scan(string path, ScanProgress progress, CancellationToken cancellationToken);
}
