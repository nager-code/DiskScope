using Avalonia;
using Avalonia.Controls;

namespace DiskScope.Controls;

/// <summary>
/// A row of a table. Each child names its column and is put where <see cref="TableColumns"/> has that column. A child
/// without a column covers the whole row.
/// </summary>
public class TableRow : Panel
{
    /// <summary>The columns of a table. Set once around the table, for its header and rows.</summary>
    public static readonly AttachedProperty<TableColumns?> ColumnsProperty =
        AvaloniaProperty.RegisterAttached<TableRow, Control, TableColumns?>("Columns", inherits: true);

    /// <summary>The name of the column that a cell belongs to.</summary>
    public static readonly AttachedProperty<string?> ColumnProperty =
        AvaloniaProperty.RegisterAttached<TableRow, Control, string?>("Column");

    private bool _isAttached;

    public static TableColumns? GetColumns(Control control) => control.GetValue(ColumnsProperty);

    public static void SetColumns(Control control, TableColumns? value) => control.SetValue(ColumnsProperty, value);

    public static string? GetColumn(Control control) => control.GetValue(ColumnProperty);

    public static void SetColumn(Control control, string? value) => control.SetValue(ColumnProperty, value);

    /// <summary>The columns as this row shows them.</summary>
    protected IReadOnlyList<ColumnSlot> Slots => GetSlots(Bounds.Width);

    protected virtual void OnColumnsChanged() => InvalidateMeasure();

    protected override Size MeasureOverride(Size availableSize)
    {
        var width = double.IsFinite(availableSize.Width) ? availableSize.Width : 0;
        var slots = GetSlots(width);
        var height = 0d;
        foreach (var child in Children)
        {
            if (GetColumn(child) is not { } column)
            {
                child.Measure(availableSize);
                continue;
            }
            var index = IndexOf(slots, column);
            child.SetCurrentValue(IsVisibleProperty, index >= 0); // Also takes it out of the reach of the keyboard
            if (index < 0) continue;
            child.Measure(new Size(slots[index].Width, availableSize.Height));
            height = Math.Max(height, child.DesiredSize.Height);
        }
        return new Size(width, height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var slots = GetSlots(finalSize.Width);
        foreach (var child in Children)
        {
            if (GetColumn(child) is not { } column) child.Arrange(new Rect(finalSize));
            else if (IndexOf(slots, column) is >= 0 and var i) child.Arrange(new Rect(slots[i].X, 0, slots[i].Width, finalSize.Height));
        }
        return finalSize;
    }

    // The columns live as long as the app. Only rows on the screen listen to them, or they would never be freed.
    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _isAttached = true;
        Follow(null, GetColumns(this));
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        _isAttached = false;
        Follow(GetColumns(this), null);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property != ColumnsProperty || !_isAttached) return;
        var (before, now) = change.GetOldAndNewValue<TableColumns?>();
        Follow(before, now);
    }

    private void Follow(TableColumns? before, TableColumns? now)
    {
        if (before is not null) before.Changed -= OnColumnsChanged;
        if (now is null) return;
        now.Changed += OnColumnsChanged;
        OnColumnsChanged();
    }

    private void OnColumnsChanged(object? sender, EventArgs e) => OnColumnsChanged();

    private IReadOnlyList<ColumnSlot> GetSlots(double width) => GetColumns(this)?.Arrange(width) ?? [];

    private static int IndexOf(IReadOnlyList<ColumnSlot> slots, string column)
    {
        for (var i = 0; i < slots.Count; i++)
        {
            if (slots[i].Name == column) return i;
        }
        return -1;
    }
}
