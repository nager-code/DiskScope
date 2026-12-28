namespace DiskScope.Core.Analysis.Duplicates;

public enum DuplicateStage
{
    /// <summary>Reading the start and the end of the files that have the same size as another one.</summary>
    Sampling,

    /// <summary>Reading parts in the middle of the large files that are still alike.</summary>
    Probing,

    /// <summary>Reading the files that are still alike to the end.</summary>
    Comparing,
}

/// <summary>How far the search is. Written by its threads, read by the window at its own pace.</summary>
public sealed class DuplicateProgress
{
    private long _done;
    private long _total;
    private int _stage;

    public DuplicateStage Stage => (DuplicateStage)Volatile.Read(ref _stage);

    /// <summary>Files while sampling and probing, bytes while comparing.</summary>
    public long Done => Interlocked.Read(ref _done);

    public long Total => Interlocked.Read(ref _total);

    public void Start(DuplicateStage stage, long total)
    {
        Interlocked.Exchange(ref _done, 0);
        Interlocked.Exchange(ref _total, total);
        Volatile.Write(ref _stage, (int)stage);
    }

    public void Add(long done) => Interlocked.Add(ref _done, done);
}
