using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace Cactus.Desktop.Views;

/// <summary>Visible while the value is the same as the parameter, or the other way round.</summary>
public sealed class VisibleForConverter : IValueConverter
{
    public bool IsReversed { get; set; }

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        Equals(value, parameter) != IsReversed ? Visibility.Visible : Visibility.Collapsed;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotSupportedException();
}
