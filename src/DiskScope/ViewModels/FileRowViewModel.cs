using DiskScope.Core;
using DiskScope.Core.Model;

namespace DiskScope.ViewModels;

/// <summary>A file in a list. Its texts are made when the row comes into view.</summary>
/// <param name="largestSize">The space on the drive that fills the bar.</param>
public sealed class FileRowViewModel(FileSystemTree tree, int file, long largestSize)
{
    public string Name => tree.GetFileName(file);

    public string Folder => tree.GetFolderPath(tree.Files[file].Folder);

    public string Path => tree.GetFilePath(file);

    /// <summary>The size of the contents.</summary>
    public string Size => SizeText.Format(tree.Files[file].Size);

    /// <summary>The space on the drive, which the list is ordered by.</summary>
    public string SizeOnDrive => SizeText.Format(tree.Files[file].SizeOnDrive);

    /// <summary>Whether the scan knows the space on the drive, so that it is worth a column of its own.</summary>
    public bool ShowsSizeOnDrive => tree.KnowsSizeOnDrive;

    public string Modified => Texts.Time(tree.Files[file].LastWriteTicks);

    public double Share => largestSize > 0 ? (double)tree.Files[file].SizeOnDrive / largestSize : 0;
}
