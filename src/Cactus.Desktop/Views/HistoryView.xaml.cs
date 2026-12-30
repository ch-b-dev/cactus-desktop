using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using Cactus.Desktop.ViewModels;

namespace Cactus.Desktop.Views;

public partial class HistoryView : UserControl
{
    public HistoryView() => InitializeComponent();

    private HistoryViewModel Model => (HistoryViewModel)DataContext;

    public void FocusBox() => SearchBox.Focus();

    private void OnOpen(object sender, RoutedEventArgs e) => Model.Open(Rows.Of<HistoryRow>(sender), Rows.WantsNewTab);

    private void OnRowMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Middle) return;
        Model.Open(Rows.Of<HistoryRow>(sender), inNewTab: true);
        e.Handled = true;
    }

    private void OnDelete(object sender, RoutedEventArgs e) => Model.Delete(Rows.Of<HistoryRow>(sender));

    private void OnClearMenu(object sender, RoutedEventArgs e)
    {
        ClearButton.ContextMenu!.PlacementTarget = ClearButton;
        ClearButton.ContextMenu.Placement = PlacementMode.Bottom;
        ClearButton.ContextMenu.IsOpen = true;
    }

    private async void OnClear(object sender, RoutedEventArgs e) => await Model.ClearAsync((HistoryRange)((MenuItem)sender).Tag);
}
