using System.Globalization;
using Avalonia;

namespace DiskScope;

internal static class Program
{
    /// <summary>A path as the first argument is scanned right away: DiskScope C:\</summary>
    [STAThread]
    public static void Main(string[] args)
    {
        // The app is in English, and so are its numbers, whatever the system is set to
        CultureInfo.DefaultThreadCurrentCulture = CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        CultureInfo.DefaultThreadCurrentUICulture = CultureInfo.CurrentUICulture = CultureInfo.InvariantCulture;
        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            .LogToTrace();
}
