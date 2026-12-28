using CommunityToolkit.Mvvm.ComponentModel;
using DiskScope.Core;
using DiskScope.Core.Model;

namespace DiskScope.ViewModels;

/// <summary>A folder in the folder tree. Its texts are made when the row comes into view.</summary>
/// <param name="shareOfFiles">Whether the bar shows the share of the files instead of the share of the size.</param>
public sealed partial class FolderRowViewModel(FileSystemTree tree, int folder, int level, bool shareOfFiles) : ObservableObject
{
    private const double IndentPerLevel = 18;

    public int Folder { get; } = folder;

    public int Level { get; } = level;

    public double Indent => Level * IndentPerLevel;

    [ObservableProperty]
    public partial bool IsExpanded { get; set; }

    public bool HasFolders => Entry.FolderCount > 0;

    public string Name => tree.GetFolderName(Folder);

    public string Path => tree.GetFolderPath(Folder);

    public string Size => SizeText.Format(Entry.TotalSize);

    public string Files => Texts.Number(Entry.TotalFiles);

    public string DirectFiles => Texts.Number(Entry.FileCount);

    public string Folders => Texts.Number(Entry.TotalFolders);

    public string Modified => Texts.Time(Entry.LastWriteTicks);

    /// <summary>The share of the folder this one is in, from 0 to 1.</summary>
    public double Share
    {
        get
        {
            if (Entry.Parent < 0) return 1;
            ref readonly var parent = ref tree.Folders[Entry.Parent];
            double part = shareOfFiles ? Entry.TotalFiles : Entry.TotalSize;
            double whole = shareOfFiles ? parent.TotalFiles : parent.TotalSize;
            return whole > 0 ? part / whole : 0;
        }
    }

    public string ShareText => $"{Share * 100:0.0} %";

    private ref readonly FolderEntry Entry => ref tree.Folders[Folder];
}
