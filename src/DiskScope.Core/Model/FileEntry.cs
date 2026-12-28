namespace DiskScope.Core.Model;

/// <summary>A file of a scan. A plain value in one large array, so that millions of them stay cheap.</summary>
public readonly struct FileEntry
{
    internal FileEntry(NameRef name, int folder, long size, long lastWriteTicks)
    {
        Name = name;
        Folder = folder;
        Size = size;
        LastWriteTicks = lastWriteTicks;
    }

    internal NameRef Name { get; }

    /// <summary>The index of the folder the file is in.</summary>
    public int Folder { get; }

    /// <summary>The size in bytes; 0 for links and for files that are only in the cloud.</summary>
    public long Size { get; }

    /// <summary>The time of the last change as UTC ticks; 0 when it is not known.</summary>
    public long LastWriteTicks { get; }
}
