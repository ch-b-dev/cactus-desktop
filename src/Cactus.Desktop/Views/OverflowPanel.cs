using System.Windows;
using System.Windows.Controls;

namespace Cactus.Desktop.Views;

/// <summary>A row that hides what doesn't fit completely.</summary>
public sealed class OverflowPanel : Panel
{
    /// <summary>How many children are shown.</summary>
    public int ShownCount { get; private set; }

    public event EventHandler? ShownCountChanged;

    protected override Size MeasureOverride(Size availableSize)
    {
        double width = 0, height = 0;
        foreach (UIElement child in InternalChildren)
        {
            child.Measure(new Size(double.PositiveInfinity, availableSize.Height));
            width += child.DesiredSize.Width;
            height = Math.Max(height, child.DesiredSize.Height);
        }
        return new Size(Math.Min(width, availableSize.Width), height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        double x = 0;
        var shown = 0;
        var fits = true;
        foreach (UIElement child in InternalChildren)
        {
            var width = child.DesiredSize.Width;
            // Half a pixel, because sizes are rounded to the screen
            fits = fits && x + width <= finalSize.Width + 0.5;
            // Hidden and not collapsed, because the size is still needed. The keyboard skips hidden things.
            child.Visibility = fits ? Visibility.Visible : Visibility.Hidden;
            child.Arrange(new Rect(fits ? x : 0, 0, width, finalSize.Height));
            if (!fits) continue;
            x += width;
            shown++;
        }
        if (shown != ShownCount)
        {
            ShownCount = shown;
            ShownCountChanged?.Invoke(this, EventArgs.Empty);
        }
        return finalSize;
    }
}
