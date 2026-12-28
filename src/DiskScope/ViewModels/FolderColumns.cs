using DiskScope.Controls;
using DiskScope.Services;

namespace DiskScope.ViewModels;

/// <summary>The columns of "Files per folder", in the order and widths that the user gave them.</summary>
public static class FolderColumns
{
    /// <summary>Loads the columns from the settings. Changes to them are saved there.</summary>
    public static TableColumns Load(ISettingsStore settings)
    {
        // In a narrow window those that matter least are left out, so that the names keep their room
        var columns = new TableColumns(
            new TableColumn("Folder", null),
            new TableColumn("Files", 70),
            new TableColumn("DirectFiles", 100),
            new TableColumn("Subfolders", 82, HiddenBelow: 736),
            new TableColumn("Size", 84),
            new TableColumn("Share", 140),
            new TableColumn("Modified", 124, HiddenBelow: 866));
        columns.Restore(settings.Current.FolderColumns.Select(c => (c.Name, c.Width)));
        columns.Edited += (_, _) =>
        {
            settings.Current.FolderColumns = columns.IsDefault ? [] : [.. columns.Current.Select(c => new ColumnSetting(c.Name, c.Width))];
            settings.Save();
        };
        return columns;
    }
}
