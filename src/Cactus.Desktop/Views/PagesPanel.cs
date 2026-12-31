using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Cactus.Desktop.Views;

/// <summary>
/// The place for the pages of all tabs, one on top of the other, or two of them next to each other. The user can move the
/// line between them. A web page covers everything of WPF, so all that is drawn here lies next to the pages.
/// </summary>
public sealed class PagesPanel : Panel
{
    private const double Gap = 8;

    // Above both pages, where a line shows which one is in use
    private const double LineHeight = 3;
    private const double MinRatio = 0.25;

    private UIElement? left;
    private UIElement? right;
    private bool isRightActive;
    private double ratio = 0.5;

    /// <summary>The sides or their sizes changed.</summary>
    public event Action? SidesChanged;

    /// <summary>A click on a side that shows no page, because it is a new tab. The value is true for the right one.</summary>
    public event Action<bool>? SideClicked;

    public bool IsSplit => left is not null && right is not null;

    /// <summary>What the page in use covers, from the edges of this panel.</summary>
    public Thickness ActivePlace
    {
        get
        {
            if (!IsSplit) return default;
            var place = PlaceOf(isRightActive ? right! : left!, RenderSize);
            return new Thickness(place.Left, place.Top, Math.Max(0, ActualWidth - place.Right), 0);
        }
    }

    /// <summary>Shows two pages next to each other, or one with null.</summary>
    public void SetSides(UIElement? newLeft, UIElement? newRight, bool rightIsActive)
    {
        if (left == newLeft && right == newRight && isRightActive == rightIsActive) return;
        if (!IsSplit) ratio = 0.5;
        (left, right, isRightActive) = (newLeft, newRight, rightIsActive);
        Refresh();
    }

    /// <param name="x">Where the middle of the line should be.</param>
    internal void MoveLine(double x)
    {
        if (!IsSplit || ActualWidth <= 0) return;
        ratio = Math.Clamp(x / ActualWidth, MinRatio, 1 - MinRatio);
        Refresh();
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var size = new Size(Finite(availableSize.Width), Finite(availableSize.Height));
        foreach (UIElement child in InternalChildren) child.Measure(PlaceOf(child, size).Size);
        return size;

        static double Finite(double length) => double.IsInfinity(length) ? 0 : length;
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        foreach (UIElement child in InternalChildren) child.Arrange(PlaceOf(child, finalSize));
        // Now the place of the page in use is known
        if (IsSplit) Dispatcher.BeginInvoke(() => SidesChanged?.Invoke());
        return finalSize;
    }

    protected override void OnRender(DrawingContext context)
    {
        base.OnRender(context);
        // Something to click on
        context.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
        if (!IsSplit) return;
        var line = PlaceOf(isRightActive ? right! : left!, RenderSize);
        context.DrawRoundedRectangle((Brush)FindResource("Accent"), null, new Rect(line.Left, 0, line.Width, LineHeight - 1), 1, 1);
        var middle = LineAt(RenderSize.Width);
        context.DrawRoundedRectangle((Brush)FindResource("Outline"), null, new Rect(middle - 1.5, RenderSize.Height / 2 - 24, 3, 48), 1.5, 1.5);
        foreach (var side in new[] { left!, right! })
        {
            if (side.Visibility == Visibility.Visible || side == (isRightActive ? right : left)) continue;
            var place = PlaceOf(side, RenderSize);
            var text = new FormattedText("New tab", CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new Typeface("Segoe UI"), 15,
                (Brush)FindResource("QuietText"), VisualTreeHelper.GetDpi(this).PixelsPerDip);
            context.DrawText(text, new Point(place.Left + (place.Width - text.Width) / 2, place.Top + (place.Height - text.Height) / 2));
        }
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        if (!IsSplit) return;
        var x = e.GetPosition(this).X;
        if (Math.Abs(x - LineAt(ActualWidth)) <= Gap / 2 + 1) CaptureMouse();
        else SideClicked?.Invoke(x > LineAt(ActualWidth));
        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var x = e.GetPosition(this).X;
        Cursor = IsSplit && (IsMouseCaptured || Math.Abs(x - LineAt(ActualWidth)) <= Gap / 2 + 1) ? Cursors.SizeWE : null;
        if (IsMouseCaptured) MoveLine(x);
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        ReleaseMouseCapture();
    }

    private double LineAt(double width) => Math.Round(width * ratio);

    private Rect PlaceOf(UIElement child, Size size)
    {
        if (!IsSplit || (child != left && child != right)) return new Rect(size);
        var line = LineAt(size.Width);
        var height = Math.Max(0, size.Height - LineHeight);
        return child == left
            ? new Rect(0, LineHeight, Math.Max(0, line - Gap / 2), height)
            : new Rect(line + Gap / 2, LineHeight, Math.Max(0, size.Width - line - Gap / 2), height);
    }

    internal void Refresh()
    {
        InvalidateMeasure();
        InvalidateArrange();
        InvalidateVisual();
        SidesChanged?.Invoke();
    }
}
