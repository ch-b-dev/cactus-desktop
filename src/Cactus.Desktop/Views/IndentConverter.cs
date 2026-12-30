using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace Cactus.Desktop.Views;

/// <summary>Moves a name to the right for every folder around it.</summary>
public sealed class IndentConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        new Thickness(Math.Min((int)value, 8) * 16, 0, 0, 0);

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotSupportedException();
}
