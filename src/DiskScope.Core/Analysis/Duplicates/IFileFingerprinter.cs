namespace DiskScope.Core.Analysis.Duplicates;

/// <summary>Reads files to tell whether their contents are the same.</summary>
public interface IFileFingerprinter
{
    /// <summary>Files up to this size are covered by the sample as a whole.</summary>
    long SampleLength { get; }

    /// <summary>
    /// Reads only the start and the end of a file. That is enough to tell most files of the same size apart.
    /// Null when the file cannot be read, is only in the cloud, or no longer has the size it had.
    /// </summary>
    FileSample? ReadSample(string path, long expectedSize);

    /// <summary>Reads a whole file. Null when it cannot be read or no longer has the size it had.</summary>
    /// <param name="bytesRead">Called with the number of bytes after each piece.</param>
    UInt128? ReadAll(string path, long expectedSize, Action<long> bytesRead, CancellationToken cancellationToken);
}

/// <param name="Hash">Of the start and the end of the file.</param>
/// <param name="Identity">The file behind the path; null when the system cannot tell.</param>
public readonly record struct FileSample(UInt128 Hash, FileIdentity? Identity);
