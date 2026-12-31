using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Cactus.Desktop.ViewModels;

namespace Cactus.Desktop.Views;

public partial class StartPageView : UserControl
{
    public StartPageView() => InitializeComponent();

    private ShortcutsViewModel Shortcuts => ((BrowserViewModel)DataContext).Shortcuts;

    public void FocusBox() => Box.Focus();

    private void OnKey(object sender, KeyEventArgs e)
    {
        if (DataContext is BrowserViewModel model) SuggestionsPopup.HandleKey(Box, model.StartSuggestions, e);
    }

    private void OnLeft(object sender, KeyboardFocusChangedEventArgs e) => (DataContext as BrowserViewModel)?.StartSuggestions.Close();

    private void OnOpen(object sender, RoutedEventArgs e) => Shortcuts.Open(Rows.Of<ShortcutRow>(sender), Rows.WantsNewTab);

    private void OnOpenInNewTab(object sender, RoutedEventArgs e) => Shortcuts.Open(Rows.Of<ShortcutRow>(sender), inNewTab: true);

    private void OnTileMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Middle) return;
        Shortcuts.Open(Rows.Of<ShortcutRow>(sender), inNewTab: true);
        e.Handled = true;
    }

    private void OnAdd(object sender, RoutedEventArgs e) => ShowEditor((UIElement)sender, Shortcuts.Add());

    private void OnEdit(object sender, RoutedEventArgs e)
    {
        var row = Rows.Of<ShortcutRow>(sender);
        // After the menu is gone, because it takes the focus with it
        Dispatcher.BeginInvoke(() => ShowEditor(TileOf(row) ?? this, Shortcuts.Edit(row)), DispatcherPriority.Input);
    }

    private void OnMove(object sender, RoutedEventArgs e)
    {
        var row = Rows.Of<ShortcutRow>(sender);
        Shortcuts.Move(row, int.Parse((string)((FrameworkElement)sender).Tag, System.Globalization.CultureInfo.InvariantCulture));
        // The button has a new place, where the keyboard can go on
        Dispatcher.BeginInvoke(() => TileOf(row)?.Focus(), DispatcherPriority.Input);
    }

    private void OnRemove(object sender, RoutedEventArgs e) => Shortcuts.Remove(Rows.Of<ShortcutRow>(sender).Shortcut);

    private void ShowEditor(UIElement target, ShortcutEditorViewModel editor)
    {
        Editor.DataContext = editor;
        EditorPopup.PlacementTarget = target;
        EditorPopup.IsOpen = true;
        Editor.FocusAddress();
    }

    private void OnEditorDone(object? sender, EventArgs e) => EditorPopup.IsOpen = false;

    private UIElement? TileOf(ShortcutRow row)
    {
        Tiles.UpdateLayout();
        // The place holds the template, and that the button
        return Tiles.ItemContainerGenerator.ContainerFromItem(row) is ContentPresenter place && System.Windows.Media.VisualTreeHelper.GetChildrenCount(place) > 0
            ? System.Windows.Media.VisualTreeHelper.GetChild(place, 0) as UIElement
            : null;
    }
}
