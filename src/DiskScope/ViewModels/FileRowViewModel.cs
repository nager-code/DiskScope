using DiskScope.Core;
using DiskScope.Core.Model;

namespace DiskScope.ViewModels;

/// <summary>A file in a list. Its texts are made when the row comes into view.</summary>
/// <param name="largestSize">The size that fills the bar.</param>
public sealed class FileRowViewModel(FileSystemTree tree, int file, long largestSize)
{
    public string Name => tree.GetFileName(file);

    public string Folder => tree.GetFolderPath(tree.Files[file].Folder);

    public string Path => tree.GetFilePath(file);

    public string Size => SizeText.Format(tree.Files[file].Size);

    public string Modified => Texts.Time(tree.Files[file].LastWriteTicks);

    public double Share => largestSize > 0 ? (double)tree.Files[file].Size / largestSize : 0;
}
