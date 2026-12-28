namespace DiskScope.Core.Model;

/// <summary>What a scan knows about the contents of a folder. All but the first look empty, but need not be.</summary>
public enum FolderContent : byte
{
    /// <summary>The folder was read.</summary>
    Known,

    /// <summary>The user has no right to look into the folder.</summary>
    NoAccess,

    /// <summary>Reading the folder failed for another reason; it may have been deleted during the scan.</summary>
    Unreadable,

    /// <summary>A link to another folder, which is not followed: the files count where they really are.</summary>
    Link,

    /// <summary>Another drive appears in this folder. A scan stays on its drive.</summary>
    OtherDrive,
}
