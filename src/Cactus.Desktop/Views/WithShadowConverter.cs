using System.Globalization;
using System.Windows.Data;

namespace Cactus.Desktop.Views;

/// <summary>The width of a popup whose card is as wide as something else. The shadow needs room on both sides.</summary>
public sealed class WithShadowConverter : IValueConverter
{
    // The same as in the PopupCard style
    private const double Margin = 12;

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => (double)value + 2 * Margin;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotSupportedException();
}
