using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;

namespace DiskScope.Controls;

/// <summary>
/// A bar that is filled in part. Much lighter than a ProgressBar, because every row of a table has one and the tables
/// have to scroll smoothly.
/// </summary>
public sealed class ShareBar : Control
{
    public static readonly StyledProperty<double> ValueProperty =
        AvaloniaProperty.Register<ShareBar, double>(nameof(Value));

    public static readonly StyledProperty<IBrush?> BackgroundProperty =
        Border.BackgroundProperty.AddOwner<ShareBar>();

    public static readonly StyledProperty<IBrush?> ForegroundProperty =
        TextElement.ForegroundProperty.AddOwner<ShareBar>();

    static ShareBar()
    {
        AffectsRender<ShareBar>(ValueProperty, BackgroundProperty, ForegroundProperty);
        IsHitTestVisibleProperty.OverrideDefaultValue<ShareBar>(false);
    }

    /// <summary>The filled share, from 0 to 1.</summary>
    public double Value
    {
        get => GetValue(ValueProperty);
        set => SetValue(ValueProperty, value);
    }

    public IBrush? Background
    {
        get => GetValue(BackgroundProperty);
        set => SetValue(BackgroundProperty, value);
    }

    public IBrush? Foreground
    {
        get => GetValue(ForegroundProperty);
        set => SetValue(ForegroundProperty, value);
    }

    public override void Render(DrawingContext context)
    {
        var bounds = new Rect(Bounds.Size);
        var radius = bounds.Height / 2;
        context.DrawRectangle(Background, null, bounds, radius, radius);

        var width = bounds.Width * Math.Clamp(Value, 0, 1);
        if (width <= 0) return;
        // Clipped to the shape of the bar, so that a small share does not stick out at the round end
        using (context.PushClip(new RoundedRect(bounds, radius)))
        {
            context.DrawRectangle(Foreground, null, bounds.WithWidth(Math.Max(1, width)));
        }
    }
}
