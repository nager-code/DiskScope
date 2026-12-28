namespace DiskScope.Services;

public enum ThemeChoice { System, Light, Dark }

public sealed class AppSettings
{
    public ThemeChoice Theme { get; set; } = ThemeChoice.System;

    /// <summary>The folders the user added next to the drives.</summary>
    public List<string> Folders { get; set; } = [];

    /// <summary>The search for duplicates ignores files smaller than this.</summary>
    public long MinimumDuplicateSize { get; set; } = 1024 * 1024;

    /// <summary>The columns of "Files per folder" from left to right. Empty as long as they are as they came.</summary>
    public List<ColumnSetting> FolderColumns { get; set; } = [];
}

/// <param name="Width">Null for the column that takes the room the others leave.</param>
public sealed record ColumnSetting(string Name, double? Width);
