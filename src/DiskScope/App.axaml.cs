using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using DiskScope.Services;
using DiskScope.Views;

namespace DiskScope;

public partial class App : Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var window = new MainWindow();
            var main = CompositionRoot.CreateMainWindow(new TopLevelUiServices(window), new ThemeService(this), () => desktop.Shutdown());
            window.DataContext = main;
            desktop.MainWindow = window;
            if (desktop.Args is [{ Length: > 0 } path, ..]) main.OpenAndScan(path);
        }
        base.OnFrameworkInitializationCompleted();
    }
}
