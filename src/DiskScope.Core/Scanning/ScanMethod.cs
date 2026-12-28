namespace DiskScope.Core.Scanning;

public enum ScanMethod
{
    /// <summary>Folder by folder, as any program may.</summary>
    Folders,

    /// <summary>The Master File Table of an NTFS drive, read in one go. Needs administrator rights.</summary>
    MasterFileTable,
}
