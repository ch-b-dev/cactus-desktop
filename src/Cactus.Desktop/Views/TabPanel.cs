using System.Windows;
using System.Windows.Controls;
using Cactus.Desktop.ViewModels;

namespace Cactus.Desktop.Views;

/// <summary>A row in which all tabs are equally wide. They get narrower when there are many. Or a list, one below the other.</summary>
public sealed class TabPanel : Panel
{
    private const double Widest = 220;
    private const double Narrowest = 44;

    public static readonly DependencyProperty RoomProperty = DependencyProperty.Register(
        nameof(Room), typeof(double), typeof(TabPanel),
        new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsMeasure));

    /// <summary>The width that the tabs should fit in. Very many tabs are wider, and scroll.</summary>
    public double Room
    {
        get => (double)GetValue(RoomProperty);
        set => SetValue(RoomProperty, value);
    }

    public static readonly DependencyProperty IsVerticalProperty = DependencyProperty.Register(
        nameof(IsVertical), typeof(bool), typeof(TabPanel),
        new FrameworkPropertyMetadata(false, FrameworkPropertyMetadataOptions.AffectsMeasure));

    /// <summary>The tabs lie below each other, as wide as the list.</summary>
    public bool IsVertical
    {
        get => (bool)GetValue(IsVerticalProperty);
        set => SetValue(IsVerticalProperty, value);
    }

    private const double LineHeight = 38;

    protected override Size MeasureOverride(Size availableSize)
    {
        if (IsVertical)
        {
            var line = new Size(availableSize.Width, LineHeight);
            foreach (UIElement child in InternalChildren) child.Measure(line);
            return new Size(double.IsInfinity(line.Width) ? 0 : line.Width, LineHeight * InternalChildren.Count);
        }
        var height = double.IsInfinity(availableSize.Height) ? 0 : availableSize.Height;
        double titles = 0;
        var count = 0;
        foreach (UIElement child in InternalChildren)
        {
            if (IsTab(child))
            {
                count++;
                continue;
            }
            child.Measure(new Size(double.PositiveInfinity, availableSize.Height));
            titles += child.DesiredSize.Width;
        }
        var width = count == 0 ? 0 : Math.Floor(Math.Clamp((Room - titles) / count, Narrowest, Widest));
        foreach (UIElement child in InternalChildren)
        {
            if (IsTab(child)) child.Measure(new Size(width, availableSize.Height));
        }
        tabWidth = width;
        return new Size(titles + width * count, height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        if (IsVertical)
        {
            for (var i = 0; i < InternalChildren.Count; i++)
            {
                var child = InternalChildren[i];
                var wide = IsTab(child) ? finalSize.Width : Math.Min(child.DesiredSize.Width, finalSize.Width);
                child.Arrange(new Rect(0, i * LineHeight, wide, LineHeight));
            }
            return finalSize;
        }
        double x = 0;
        foreach (UIElement child in InternalChildren)
        {
            var width = IsTab(child) ? tabWidth : child.DesiredSize.Width;
            child.Arrange(new Rect(x, 0, width, finalSize.Height));
            x += width;
        }
        return finalSize;
    }

    private double tabWidth;

    private static bool IsTab(UIElement child) => child is ContentPresenter { Content: TabViewModel };
}
