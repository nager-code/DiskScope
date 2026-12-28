namespace DiskScope.Services;

public interface IThemeService
{
    /// <summary>Whether the app is dark right now, by choice or because the system is.</summary>
    bool IsDark { get; }

    event EventHandler? Changed;

    void Apply(ThemeChoice theme);
}
