using System.Windows;
using System.Windows.Media;
using Cactus.Core;

namespace Cactus.Desktop.Views;

/// <summary>Draws a wallpaper, low enough to leave the search box and the shortcuts on a calm sky.</summary>
public sealed class Desert : FrameworkElement
{
    public static readonly DependencyProperty WallpaperProperty = DependencyProperty.Register(
        nameof(Wallpaper), typeof(Wallpaper), typeof(Desert), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty IsDarkProperty = DependencyProperty.Register(
        nameof(IsDark), typeof(bool), typeof(Desert), new FrameworkPropertyMetadata(true, FrameworkPropertyMetadataOptions.AffectsRender));

    public Wallpaper? Wallpaper
    {
        get => (Wallpaper?)GetValue(WallpaperProperty);
        set => SetValue(WallpaperProperty, value);
    }

    public bool IsDark
    {
        get => (bool)GetValue(IsDarkProperty);
        set => SetValue(IsDarkProperty, value);
    }

    /// <summary>For the small pictures in the settings.</summary>
    public double CornerRadius { get; set; }

    protected override void OnRender(DrawingContext drawing)
    {
        var (width, height) = (ActualWidth, ActualHeight);
        if (Wallpaper?.SceneFor(IsDark) is not { } scene || width <= 0 || height <= 0) return;
        drawing.PushClip(new RectangleGeometry(new Rect(0, 0, width, height), CornerRadius, CornerRadius));

        var sky = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(0, 1) };
        sky.GradientStops.Add(new GradientStop(ToColor(scene.Sky[0]), 0));
        sky.GradientStops.Add(new GradientStop(ToColor(scene.Sky[1]), 0.4));
        sky.GradientStops.Add(new GradientStop(ToColor(scene.Sky[2]), 0.85));
        drawing.DrawRectangle(sky, null, new Rect(0, 0, width, height));

        var sun = new Point(width * 0.74, height * 0.7);
        var radius = Math.Min(width, height) * 0.09;
        var glow = new RadialGradientBrush(ToColor(scene.Sun, 0x59), ToColor(scene.Sun, 0));
        drawing.DrawEllipse(glow, null, sun, radius * 4, radius * 4);
        drawing.DrawEllipse(ThemeManager.ToBrush(scene.Sun), null, sun, radius, radius);

        DrawDune(0, 0.76, 0.70, 0.80, 0.74);
        DrawCactus(0.7, new Point(width * 0.86, height * 0.785), height * 0.05);
        DrawDune(1, 0.80, 0.86, 0.73, 0.79);
        DrawCactus(1, new Point(width * 0.17, height * 0.865), height * 0.11);
        DrawDune(2, 0.90, 0.82, 0.92, 0.85);
        drawing.Pop();

        // A hill that starts at left and ends at right, as parts of the height. The others bend it.
        void DrawDune(int index, double left, double firstBend, double secondBend, double right)
        {
            var shape = new StreamGeometry();
            using (var line = shape.Open())
            {
                line.BeginFigure(new Point(0, height * left), isFilled: true, isClosed: true);
                line.BezierTo(new Point(width * 0.33, height * firstBend), new Point(width * 0.66, height * secondBend), new Point(width, height * right), true, true);
                line.LineTo(new Point(width, height), true, false);
                line.LineTo(new Point(0, height), true, false);
            }
            var shade = new LinearGradientBrush(ToColor(scene.Dunes[index]), ToColor(scene.Dunes[^1]), new Point(0, height * 0.7), new Point(0, height))
            {
                MappingMode = BrushMappingMode.Absolute
            };
            drawing.DrawGeometry(shade, null, shape);
        }

        void DrawCactus(double opacity, Point foot, double tall)
        {
            // The parts overlap, so they are made see-through together
            drawing.PushOpacity(opacity);
            var brush = ThemeManager.ToBrush(scene.Cactus);
            var trunk = MakePen(0.2);
            var arm = MakePen(0.13);
            DrawLine(trunk, 0, 0, 0, 0.9);
            DrawLine(arm, 0, 0.35, -0.28, 0.35);
            DrawLine(arm, -0.28, 0.35, -0.28, 0.62);
            DrawLine(arm, 0, 0.48, 0.28, 0.48);
            DrawLine(arm, 0.28, 0.48, 0.28, 0.75);
            drawing.Pop();

            Pen MakePen(double thickness) => new(brush, tall * thickness) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };

            void DrawLine(Pen pen, double fromX, double fromY, double toX, double toY) => drawing.DrawLine(
                pen, new Point(foot.X + fromX * tall, foot.Y - fromY * tall), new Point(foot.X + toX * tall, foot.Y - toY * tall));
        }
    }

    private static Color ToColor(Rgb color, byte alpha = 0xFF) => Color.FromArgb(alpha, color.R, color.G, color.B);
}
