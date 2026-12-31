using System.Windows;
using System.Windows.Media;
using Cactus.Core;

namespace Cactus.Desktop.Views;

/// <summary>Draws a QR code, always black on white, because many cameras can't read it the other way round.</summary>
public sealed class QrPicture : FrameworkElement
{
    // The white edge that the standard asks for
    private const int Edge = 4;

    // Smaller squares are hard for a camera, so a long address gets a bigger picture
    private const double MinSquare = 3;
    private const double UsualSize = 260;

    public QrCode? Code
    {
        get;
        set
        {
            field = value;
            if (value is not null) Width = Height = Math.Max(MinSquare, Math.Floor(UsualSize / (value.Size + 2 * Edge))) * (value.Size + 2 * Edge);
            InvalidateVisual();
        }
    }

    protected override void OnRender(DrawingContext context)
    {
        context.DrawRectangle(Brushes.White, null, new Rect(RenderSize));
        if (Code is not { } code) return;
        // Whole pixels, or thin grey lines would appear between the squares
        var scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
        var square = Math.Max(1, Math.Floor(Math.Min(ActualWidth, ActualHeight) * scale / (code.Size + 2 * Edge))) / scale;
        var from = Math.Round((ActualWidth - square * code.Size) / 2 * scale) / scale;
        var shape = new StreamGeometry();
        using (var draw = shape.Open())
        {
            for (var y = 0; y < code.Size; y++)
            {
                for (var x = 0; x < code.Size; x++)
                {
                    if (!code[x, y]) continue;
                    var start = x;
                    while (x + 1 < code.Size && code[x + 1, y]) x++;
                    var (left, right, top, bottom) = (from + start * square, from + (x + 1) * square, from + y * square, from + (y + 1) * square);
                    draw.BeginFigure(new Point(left, top), isFilled: true, isClosed: true);
                    draw.PolyLineTo([new Point(right, top), new Point(right, bottom), new Point(left, bottom)], isStroked: false, isSmoothJoin: false);
                }
            }
        }
        context.PushGuidelineSet(new GuidelineSet([from], [from]));
        context.DrawGeometry(Brushes.Black, null, shape);
        context.Pop();
    }
}
