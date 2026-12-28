namespace DiskScope.Services;

public enum ThemeChoice { System, Light, Dark }

public sealed class AppSettings
{
    public ThemeChoice Theme { get; set; } = ThemeChoice.System;

    /// <summary>The folders the user added next to the drives.</summary>
    public List<string> Folders { get; set; } = [];

    /// <summary>The search for duplicates ignores files smaller than this.</summary>
    public long MinimumDuplicateSize { get; set; } = 1024 * 1024;
}
