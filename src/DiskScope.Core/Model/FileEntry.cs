namespace DiskScope.Core.Model;

/// <summary>A file of a scan. A plain value in one large array, so that millions of them stay cheap.</summary>
public readonly struct FileEntry
{
    internal FileEntry(NameRef name, int folder, long size, long sizeOnDrive, long lastWriteTicks)
    {
        Name = name;
        Folder = folder;
        Size = size;
        SizeOnDrive = sizeOnDrive;
        LastWriteTicks = lastWriteTicks;
    }

    internal NameRef Name { get; }

    /// <summary>The index of the folder the file is in.</summary>
    public int Folder { get; }

    /// <summary>The size of the contents in bytes; 0 for links and for files that are only in the cloud.</summary>
    public long Size { get; }

    /// <summary>
    /// The space the file takes on the drive: less than <see cref="Size"/> when it is compressed or has holes, a
    /// little more when its last cluster is not full, and 0 for every name but one of a file with several names (hard
    /// links). The same as <see cref="Size"/> when the scan cannot tell, see <see cref="FileSystemTree.KnowsSizeOnDrive"/>.
    /// </summary>
    public long SizeOnDrive { get; }

    /// <summary>The time of the last change as UTC ticks; 0 when it is not known.</summary>
    public long LastWriteTicks { get; }

    /// <summary>This name as a further name of a file whose space counts under another name.</summary>
    internal FileEntry WithoutSpace() => new(Name, Folder, Size, 0, LastWriteTicks);
}
