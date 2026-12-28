using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using DiskScope.ViewModels;

namespace DiskScope.Views;

/// <summary>The keys and double clicks that every tree has.</summary>
public partial class FolderTreeView : UserControl
{
    public FolderTreeView()
    {
        InitializeComponent();
        // Before the list itself uses the arrow keys
        List.AddHandler(KeyDownEvent, OnKeyDown, RoutingStrategies.Tunnel);
        List.DoubleTapped += OnDoubleTapped;
    }

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (DataContext is not FolderTreeViewModel { SelectedRow: { } row } tree) return;
        switch (e.Key)
        {
            case Key.Right when !row.IsExpanded:
                tree.Expand(row);
                break;
            case Key.Left when row.IsExpanded:
                tree.Collapse(row);
                break;
            case Key.Left:
                tree.SelectParent(row);
                break;
            case Key.Enter or Key.Space:
                tree.ToggleCommand.Execute(row);
                break;
            default:
                return;
        }
        e.Handled = true;
    }

    private void OnDoubleTapped(object? sender, TappedEventArgs e)
    {
        // Two quick clicks on a button are not a double click on the row
        if (e.Source is not Avalonia.Visual source || source.FindAncestorOfType<Button>(includeSelf: true) is not null) return;
        if (DataContext is FolderTreeViewModel tree && source.FindAncestorOfType<ListBoxItem>(includeSelf: true)?.DataContext is FolderRowViewModel row)
        {
            tree.ToggleCommand.Execute(row);
        }
    }
}
