namespace DiskScope.Core.Scanning.Directories;

/// <summary>Decides where a scan stops, so that it stays on its drive and does not count anything twice.</summary>
public interface IScanBoundary
{
    /// <summary>The folders below a root that belong to something else, such as another drive mounted there.</summary>
    IReadOnlySet<string> GetForeignFolders(string root);

    /// <summary>Whether a folder that is a reparse point leads to another place, such as a junction or symbolic link.</summary>
    bool IsLink(string folder);
}
