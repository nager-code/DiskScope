namespace DiskScope.Core.Model;

/// <summary>A folder of a scan with the totals of everything below it.</summary>
public struct FolderEntry
{
    internal NameRef Name { get; init; }

    /// <summary>The index of the folder this one is in; -1 for the root.</summary>
    public int Parent { get; init; }

    /// <summary>The time of the last change as UTC ticks; 0 when it is not known.</summary>
    public long LastWriteTicks { get; init; }

    /// <summary>The subfolders are <see cref="FolderCount"/> folders in a row, starting with this one.</summary>
    public int FirstFolder { get; internal set; }

    /// <summary>The number of folders directly in this one.</summary>
    public int FolderCount { get; internal set; }

    /// <summary>The files directly in the folder are <see cref="FileCount"/> files in a row, starting with this one.</summary>
    public int FirstFile { get; internal set; }

    /// <summary>The number of files directly in this folder.</summary>
    public int FileCount { get; internal set; }

    /// <summary>The number of files in this folder and all folders below it.</summary>
    public int TotalFiles { get; internal set; }

    /// <summary>The number of folders below this one, at any depth.</summary>
    public int TotalFolders { get; internal set; }

    /// <summary>
    /// The sum of <see cref="FileEntry.SizeOnDrive"/> of all files in this folder and all folders below it. Where the
    /// scan knows it, also the space that these folders themselves take for their lists of entries.
    /// </summary>
    public long TotalSize { get; internal set; }

    /// <summary>Whether the folder was read, and if not, why.</summary>
    public FolderContent Content { get; internal set; }

    /// <summary>The number of folders that should have been read but could not be: this one and those below it.</summary>
    public int TotalUnread { get; internal set; }
}
