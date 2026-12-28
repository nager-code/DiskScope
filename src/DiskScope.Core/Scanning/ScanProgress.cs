namespace DiskScope.Core.Scanning;

/// <summary>
/// How far a scan is. Written by the threads of the scan, read by the window at its own pace: a scan passes hundreds of
/// thousands of files per second, far too many to report each.
/// </summary>
public sealed class ScanProgress
{
    private long _files;
    private long _folders;
    private long _bytes;
    private double _fraction = double.NaN;

    public long Files => Interlocked.Read(ref _files);

    public long Folders => Interlocked.Read(ref _folders);

    public long Bytes => Interlocked.Read(ref _bytes);

    /// <summary>The share that is done, from 0 to 1; null when the scanner cannot know it.</summary>
    public double? Fraction
    {
        get
        {
            var value = Volatile.Read(ref _fraction);
            return double.IsNaN(value) ? null : value;
        }
    }

    public void Add(long files, long folders, long bytes)
    {
        Interlocked.Add(ref _files, files);
        Interlocked.Add(ref _folders, folders);
        Interlocked.Add(ref _bytes, bytes);
    }

    public void SetFraction(double fraction) => Volatile.Write(ref _fraction, fraction);

    /// <summary>Back to the start, when another scanner takes over.</summary>
    public void Reset()
    {
        Interlocked.Exchange(ref _files, 0);
        Interlocked.Exchange(ref _folders, 0);
        Interlocked.Exchange(ref _bytes, 0);
        Volatile.Write(ref _fraction, double.NaN);
    }
}
