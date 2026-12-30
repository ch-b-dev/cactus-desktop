using System.Windows;
using System.Windows.Controls;
using Cactus.Desktop.ViewModels;

namespace Cactus.Desktop.Views;

public partial class SettingsView : UserControl
{
    public SettingsView() => InitializeComponent();

    private async void OnClearGoogle(object sender, RoutedEventArgs e)
    {
        if (Confirm("This signs you out of Google, YouTube, Gmail and the other Google sites in Cactus, and deletes what they saved.\n\nContinue?"))
            await SecurityOf(sender).ClearGoogleAsync();
    }

    private async void OnClearAll(object sender, RoutedEventArgs e)
    {
        if (Confirm("This signs you out of all sites in Cactus, and deletes everything they saved. Bookmarks, history and downloaded files stay.\n\nContinue?"))
            await SecurityOf(sender).ClearAllAsync();
    }

    private static SecurityViewModel SecurityOf(object sender) => (SecurityViewModel)((FrameworkElement)sender).DataContext;

    private bool Confirm(string text) => MessageBox.Show(
        Window.GetWindow(this)!, text, "Cactus", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes;
}
