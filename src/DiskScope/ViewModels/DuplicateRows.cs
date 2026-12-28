using DiskScope.Core;
using DiskScope.Core.Analysis.Duplicates;
using DiskScope.Core.Model;

namespace DiskScope.ViewModels;

/// <summary>The heading above files with the same contents.</summary>
public sealed class DuplicateGroupRowViewModel(FileSystemTree tree, DuplicateGroup group)
{
    public string Name => tree.GetFileName(group.Files[0]);

    public string Detail => $"{Texts.Number(group.Files.Count)} × {SizeText.Format(group.FileSize)}";

    public string Wasted => SizeText.Format(group.WastedSize);
}

/// <summary>One of the files with the same contents.</summary>
public sealed class DuplicateFileRowViewModel(FileSystemTree tree, int file)
{
    public string Path => tree.GetFilePath(file);

    public string Modified => Texts.Time(tree.Files[file].LastWriteTicks);
}
