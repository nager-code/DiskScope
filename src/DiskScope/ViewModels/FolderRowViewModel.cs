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

    /// <summary>Whether there are numbers to show. A folder that was not read would look empty with them.</summary>
    public bool IsKnown => Entry.Content == FolderContent.Known || Entry.FileCount + Entry.FolderCount > 0;

    /// <summary>The size, or why it is not known.</summary>
    public string Size => IsKnown ? SizeText.Format(Entry.TotalSize) : Entry.Content switch
    {
        FolderContent.NoAccess => "No access",
        FolderContent.Link => "Link",
        FolderContent.OtherDrive => "Other drive",
        _ => "Not readable",
    };

    public string? SizeNote => Entry.Content switch
    {
        FolderContent.NoAccess => "You do not have the rights to look into this folder. What is in it is missing in all numbers.",
        FolderContent.Unreadable => "This folder could not be read. It may have been changed during the scan. What is in it is missing in all numbers.",
        FolderContent.Link => "This is a link to another folder. Its files count where they really are.",
        FolderContent.OtherDrive => "This folder shows another drive. Scan that drive to see what is on it.",
        _ => null,
    };

    /// <summary>Whether this folder or one below it could not be read, so that its numbers may be too low.</summary>
    public bool IsIncomplete => Entry.TotalUnread > 0;

    public string? IncompleteNote => !IsIncomplete ? null
        : Entry.Content is FolderContent.NoAccess or FolderContent.Unreadable ? SizeNote
        : $"{Texts.Folders(Entry.TotalUnread)} below could not be read. There may be more in here than the numbers say.";

    public string Files => Number(Entry.TotalFiles);

    public string DirectFiles => Number(Entry.FileCount);

    public string Folders => Number(Entry.TotalFolders);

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

    public string ShareText => IsKnown ? $"{Share * 100:0.0} %" : string.Empty;

    private string Number(long value) => IsKnown ? Texts.Number(value) : "–";

    private ref readonly FolderEntry Entry => ref tree.Folders[Folder];
}
