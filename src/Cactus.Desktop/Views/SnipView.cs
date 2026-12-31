using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Cactus.Desktop.Views;

/// <summary>A picture of the page in its place. The user marks a part of it with the mouse.</summary>
public sealed class SnipView : FrameworkElement
{
    // Less is a click by mistake
    private const double MinSide = 5;

    private static readonly Brush Shade = new SolidColorBrush(Color.FromArgb(120, 0, 0, 0));

    private Point? start;
    private Rect marked = Rect.Empty;

    static SnipView() => Shade.Freeze();

    public SnipView()
    {
        Focusable = true;
        FocusVisualStyle = null;
        Cursor = Cursors.Cross;
        ClipToBounds = true;
        RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.NearestNeighbor);
    }

    /// <summary>The user is done, with a picture or without.</summary>
    public event Action<BitmapSource?>? Done;

    /// <summary>The picture of the page, or null.</summary>
    public BitmapSource? Image
    {
        get;
        set
        {
            field = value;
            start = null;
            marked = Rect.Empty;
            InvalidateVisual();
        }
    }

    protected override void OnRender(DrawingContext context)
    {
        if (Image is not { } image) return;
        var all = new Rect(RenderSize);
        context.DrawImage(image, all);
        var shade = marked.IsEmpty ? (Geometry)new RectangleGeometry(all) : new CombinedGeometry(GeometryCombineMode.Exclude, new RectangleGeometry(all), new RectangleGeometry(marked));
        context.DrawGeometry(Shade, null, shade);
        if (!marked.IsEmpty)
        {
            context.DrawRectangle(null, new Pen((Brush)FindResource("Accent"), 2), marked);
            return;
        }
        var text = new FormattedText("Drag over the part that you want to save. Esc cancels.", System.Globalization.CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            new Typeface("Segoe UI"), 15, Brushes.White, VisualTreeHelper.GetDpi(this).PixelsPerDip) { MaxTextWidth = Math.Max(1, ActualWidth - 60), TextAlignment = TextAlignment.Center };
        var card = new Rect((ActualWidth - text.WidthIncludingTrailingWhitespace) / 2 - 18, 14, text.WidthIncludingTrailingWhitespace + 36, text.Height + 20);
        context.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(230, 20, 20, 20)), null, card, 12, 12);
        context.DrawText(text, new Point((ActualWidth - text.MaxTextWidth) / 2, 24));
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        Focus();
        start = e.GetPosition(this);
        CaptureMouse();
        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (start is { } from && IsMouseCaptured) Mark(from, e.GetPosition(this));
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonUp(e);
        if (!IsMouseCaptured) return;
        ReleaseMouseCapture();
        Finish();
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        start = null;
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Key != Key.Escape) return;
        e.Handled = true;
        Done?.Invoke(null);
    }

    internal void Mark(Point from, Point to)
    {
        marked = Rect.Intersect(new Rect(from, to), new Rect(RenderSize));
        InvalidateVisual();
    }

    internal void Finish()
    {
        if (Image is not { } image || marked.IsEmpty || marked.Width < MinSide || marked.Height < MinSide)
        {
            marked = Rect.Empty;
            InvalidateVisual();
            return;
        }
        // The picture has the pixels of the screen
        var (scaleX, scaleY) = (image.PixelWidth / ActualWidth, image.PixelHeight / ActualHeight);
        var left = (int)Math.Clamp(Math.Round(marked.Left * scaleX), 0, image.PixelWidth - 1);
        var top = (int)Math.Clamp(Math.Round(marked.Top * scaleY), 0, image.PixelHeight - 1);
        var width = (int)Math.Clamp(Math.Round(marked.Width * scaleX), 1, image.PixelWidth - left);
        var height = (int)Math.Clamp(Math.Round(marked.Height * scaleY), 1, image.PixelHeight - top);
        var part = new CroppedBitmap(image, new Int32Rect(left, top, width, height));
        part.Freeze();
        Done?.Invoke(part);
    }
}
