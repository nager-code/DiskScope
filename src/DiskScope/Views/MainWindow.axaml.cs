using Avalonia.Controls;
using DiskScope.ViewModels;

namespace DiskScope.Views;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        // Whatever the user did elsewhere may have changed the drives: freed space, plugged one in
        Activated += (_, _) => (DataContext as MainWindowViewModel)?.RefreshDrivesCommand.Execute(null);
    }
}
