using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;

namespace DiskScope.Controls;

/// <summary>The header of a table. Dragging a heading moves the column, dragging the line between two changes a width.</summary>
public sealed class TableHeader : TableRow
{
    public static readonly StyledProperty<IBrush?> LineBrushProperty =
        AvaloniaProperty.Register<TableHeader, IBrush?>(nameof(LineBrush));

    public static readonly StyledProperty<IBrush?> MarkerBrushProperty =
        AvaloniaProperty.Register<TableHeader, IBrush?>(nameof(MarkerBrush));

    /// <summary>A heading that is moved less than this was clicked, not dragged.</summary>
    private const double DragThreshold = 6;

    private readonly Cursor _resizeCursor = new(StandardCursorType.SizeWestEast);
    private readonly Lines _lines;

    /// <summary>The two columns whose border is dragged.</summary>
    private (string Left, string Right)? _border;

    /// <summary>The heading under the pressed mouse button, and where it was pressed.</summary>
    private (Control Heading, double X)? _pressed;

    private bool _isMoving;

    /// <summary>How far the moved heading is from its place.</summary>
    private double _offset;

    /// <summary>The slot in front of which a moved column would land.</summary>
    private int _target;

    public TableHeader()
    {
        _lines = new Lines(this);
        Children.Add(_lines);

        // Before the buttons in it, which would keep the mouse for themselves
        AddHandler(PointerPressedEvent, OnPressed, RoutingStrategies.Tunnel);
        AddHandler(PointerMovedEvent, OnMoved, RoutingStrategies.Tunnel);
        AddHandler(PointerReleasedEvent, OnReleased, RoutingStrategies.Tunnel);
    }

    /// <summary>Draws the lines between the columns.</summary>
    public IBrush? LineBrush
    {
        get => GetValue(LineBrushProperty);
        set => SetValue(LineBrushProperty, value);
    }

    /// <summary>Marks the place where a moved column would land.</summary>
    public IBrush? MarkerBrush
    {
        get => GetValue(MarkerBrushProperty);
        set => SetValue(MarkerBrushProperty, value);
    }

    protected override void OnColumnsChanged()
    {
        base.OnColumnsChanged();
        _lines.InvalidateVisual();
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        base.ArrangeOverride(finalSize);
        // Not with a RenderTransform: the theme has buttons animate theirs
        if (_isMoving && _pressed is { } pressed && Slots.FirstOrDefault(s => s.Name == GetColumn(pressed.Heading)) is { Name: not null } slot)
        {
            pressed.Heading.Arrange(new Rect(slot.X + _offset, 0, slot.Width, finalSize.Height));
        }
        return finalSize;
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == LineBrushProperty || change.Property == MarkerBrushProperty) _lines.InvalidateVisual();
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        End();
    }

    private void OnPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        var x = e.GetPosition(this).X;
        _border = FindBorder(x);
        if (_border is not null)
        {
            e.Pointer.Capture(this);
            e.Handled = true;
        }
        else if (FindHeading(x) is { } heading)
        {
            _pressed = (heading, x);
        }
    }

    private void OnMoved(object? sender, PointerEventArgs e)
    {
        var x = e.GetPosition(this).X;
        if (_border is { } border)
        {
            GetColumns(this)?.MoveBorder(border.Left, border.Right, x, Bounds.Width);
        }
        else if (_pressed is { } pressed)
        {
            if (!_isMoving)
            {
                if (Math.Abs(x - pressed.X) < DragThreshold) return;
                _isMoving = true;
                e.Pointer.Capture(this); // Takes it from the button, which then does not count this as a click
                pressed.Heading.Opacity = 0.6;
                pressed.Heading.ZIndex = 1;
            }
            _offset = x - pressed.X;
            _target = Slots.Count(s => s.X + s.Width / 2 < x);
            InvalidateArrange();
            _lines.InvalidateVisual();
        }
        else
        {
            Cursor = FindBorder(x) is null ? null : _resizeCursor;
        }
    }

    private void OnReleased(object? sender, PointerReleasedEventArgs e)
    {
        var moved = _isMoving ? GetColumn(_pressed!.Value.Heading) : null;
        var before = _target < Slots.Count ? Slots[_target].Name : null;
        End();
        if (moved is not null) GetColumns(this)?.Move(moved, before);
    }

    /// <summary>Ends what the mouse was doing. A column that has not been dropped stays where it was.</summary>
    private void End()
    {
        if (_border is not null) GetColumns(this)?.Commit();
        if (_isMoving && _pressed is { } pressed)
        {
            pressed.Heading.ClearValue(OpacityProperty);
            pressed.Heading.ClearValue(ZIndexProperty);
            InvalidateArrange();
            _lines.InvalidateVisual();
        }
        _border = null;
        _pressed = null;
        _isMoving = false;
    }

    private (string Left, string Right)? FindBorder(double x)
    {
        var slots = Slots;
        for (var i = 1; i < slots.Count; i++)
        {
            if (x >= slots[i - 1].End && x <= slots[i].X) return (slots[i - 1].Name, slots[i].Name);
        }
        return null;
    }

    private Control? FindHeading(double x)
    {
        var name = Slots.FirstOrDefault(s => x >= s.X && x <= s.End).Name;
        return name is null ? null : Children.FirstOrDefault(c => GetColumn(c) == name);
    }

    /// <summary>The lines are a child of the header, as a panel cannot draw anything itself.</summary>
    private sealed class Lines : Control
    {
        private readonly TableHeader _header;

        public Lines(TableHeader header)
        {
            _header = header;
            IsHitTestVisible = false;
        }

        public override void Render(DrawingContext context)
        {
            var slots = _header.Slots;
            var height = Bounds.Height;
            for (var i = 1; i < slots.Count; i++)
            {
                var x = Math.Round(slots[i].X - TableColumns.Spacing / 2);
                context.FillRectangle(_header.LineBrush ?? Brushes.Transparent, new Rect(x, 9, 1, Math.Max(0, height - 18)));
            }

            if (!_header._isMoving || _header._pressed is not { } pressed) return;
            var target = _header._target;
            var moved = GetColumn(pressed.Heading);
            var staysInPlace = (target < slots.Count && slots[target].Name == moved) || (target > 0 && slots[target - 1].Name == moved);
            if (staysInPlace) return;
            var marker = target == 0 ? 0 : target == slots.Count ? Bounds.Width - 2 : slots[target].X - TableColumns.Spacing / 2 - 1;
            context.FillRectangle(_header.MarkerBrush ?? Brushes.Transparent, new Rect(Math.Round(marker), 0, 2, height));
        }
    }
}
