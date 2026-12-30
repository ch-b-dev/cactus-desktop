using System.Windows.Controls;
using System.Windows.Input;
using Cactus.Desktop.ViewModels;

namespace Cactus.Desktop.Views;

public partial class StartPageView : UserControl
{
    public StartPageView() => InitializeComponent();

    public void FocusBox() => Box.Focus();

    private void OnKey(object sender, KeyEventArgs e)
    {
        if (DataContext is BrowserViewModel model) SuggestionsPopup.HandleKey(Box, model.StartSuggestions, e);
    }

    private void OnLeft(object sender, KeyboardFocusChangedEventArgs e) => (DataContext as BrowserViewModel)?.StartSuggestions.Close();
}
