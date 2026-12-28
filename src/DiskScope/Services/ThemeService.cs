using Avalonia;
using Avalonia.Styling;

namespace DiskScope.Services;

public sealed class ThemeService : IThemeService
{
    private readonly Application _app;

    public ThemeService(Application app)
    {
        _app = app;
        app.ActualThemeVariantChanged += (_, _) => Changed?.Invoke(this, EventArgs.Empty);
    }

    public bool IsDark => _app.ActualThemeVariant == ThemeVariant.Dark;

    public event EventHandler? Changed;

    public void Apply(ThemeChoice theme) => _app.RequestedThemeVariant = theme switch
    {
        ThemeChoice.Light => ThemeVariant.Light,
        ThemeChoice.Dark => ThemeVariant.Dark,
        _ => ThemeVariant.Default,
    };
}
