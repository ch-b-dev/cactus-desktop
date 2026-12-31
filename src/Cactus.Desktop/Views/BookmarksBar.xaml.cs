using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;
using Cactus.Desktop.ViewModels;

namespace Cactus.Desktop.Views;

/// <summary>The bookmarks and folders outside every folder, below the address. What doesn't fit is in a menu.</summary>
public partial class BookmarksBar : UserControl
{
    // A menu with thousands of lines would open slowly, and nobody could use it
    private const int MaxInMenu = 100;

    private OverflowPanel? panel;

    public BookmarksBar() => InitializeComponent();

    /// <summary>The window shows the editor next to this element.</summary>
    public event Action<UIElement, BookmarkEditorViewModel>? EditorNeeded;

    /// <summary>A page opens in the current tab.</summary>
    public event Action? Opened;

    public event Action? HideWanted;
    public event Action? AllWanted;

    private BookmarksViewModel Model => (BookmarksViewModel)DataContext;

    private void OnPanelLoaded(object sender, RoutedEventArgs e)
    {
        if (panel == sender) return;
        panel = (OverflowPanel)sender;
        panel.ShownCountChanged += (_, _) => UpdateMore();
        // Bookmarks that don't fit can come and go without a change of what is shown
        Model.PropertyChanged += (_, change) =>
        {
            if (change.PropertyName == nameof(BookmarksViewModel.BarRows)) Dispatcher.BeginInvoke(UpdateMore, DispatcherPriority.Loaded);
        };
        UpdateMore();
    }

    private void UpdateMore() =>
        MoreButton.Visibility = panel!.ShownCount < Model.RowsIn(null).Count ? Visibility.Visible : Visibility.Hidden;

    private void OnOpen(object sender, RoutedEventArgs e)
    {
        var row = Rows.Of<BookmarkRow>(sender);
        if (row.Folder is { } folder) ShowMenu((UIElement)sender, Model.RowsIn(folder.Id));
        else Open(row, Rows.WantsNewTab);
    }

    private void OnRowMouseUp(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Middle || Rows.Of<BookmarkRow>(sender) is not { IsFolder: false } row) return;
        Open(row, inNewTab: true);
        e.Handled = true;
    }

    private void OnMore(object sender, RoutedEventArgs e) => ShowMenu(MoreButton, [.. Model.RowsIn(null).Skip(panel!.ShownCount)]);

    private void Open(BookmarkRow row, bool inNewTab)
    {
        Model.Open(row, inNewTab);
        if (!inNewTab) Opened?.Invoke();
    }

    // The menus of folders

    private void ShowMenu(UIElement place, IReadOnlyList<BookmarkRow> rows)
    {
        // The offset is the room for the shadow
        var menu = new ContextMenu { PlacementTarget = place, Placement = PlacementMode.Bottom, HorizontalOffset = -12 };
        Fill(menu, rows, menu);
        menu.IsOpen = true;
    }

    private void Fill(ItemsControl menu, IReadOnlyList<BookmarkRow> rows, ContextMenu outermost)
    {
        menu.Items.Clear();
        if (rows.Count == 0) menu.Items.Add(new MenuItem { Header = "This folder is empty", IsEnabled = false });
        foreach (var row in rows.Take(MaxInMenu)) menu.Items.Add(ToItem(row, outermost));
        if (rows.Count <= MaxInMenu) return;
        var all = new MenuItem { Header = "Show all bookmarks" };
        all.Click += (_, _) => AllWanted?.Invoke();
        menu.Items.Add(new Separator());
        menu.Items.Add(all);
    }

    private static MenuItem? ItemAt(object source)
    {
        for (var part = source as DependencyObject; part is not null; part = System.Windows.Media.VisualTreeHelper.GetParent(part))
        {
            if (part is MenuItem item) return item;
        }
        return null;
    }

    /// <param name="menu">The outermost menu.</param>
    private MenuItem ToItem(BookmarkRow row, ContextMenu menu)
    {
        var name = new TextBlock { Text = row.Name, MaxWidth = 300, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
        var header = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Children = { new BookmarkIcon { DataContext = row, Margin = new Thickness(0, 0, 10, 0) }, name }
        };
        var item = new MenuItem { Header = header, ToolTip = row.Tip };
        AutomationProperties.SetName(item, row.Name);
        item.PreviewMouseRightButtonUp += (_, e) =>
        {
            // The folders around this one see the click first
            if (ItemAt(e.OriginalSource) != item) return;
            e.Handled = true;
            menu.IsOpen = false;
            // Later, when the menu of the folder is gone
            Dispatcher.BeginInvoke(() => ShowRowMenu(row, menu.PlacementTarget), DispatcherPriority.Background);
        };
        if (row.Folder is { } folder)
        {
            // Filled when it opens. Until then, something has to be in it, or it wouldn't be a menu.
            item.Items.Add(new MenuItem());
            item.SubmenuOpened += (_, e) =>
            {
                // It also comes from the folders inside
                if (e.OriginalSource == item) Fill(item, Model.RowsIn(folder.Id), menu);
            };
            return item;
        }
        item.Click += (_, _) => Open(row, Rows.WantsNewTab);
        item.PreviewMouseUp += (_, e) =>
        {
            if (e.ChangedButton != MouseButton.Middle) return;
            Open(row, inNewTab: true);
            e.Handled = true;
        };
        return item;
    }

    // What can be done with a bookmark, and with the bar

    private void OnRowMenu(object sender, ContextMenuEventArgs e)
    {
        var place = (Button)sender;
        FillRowMenu(place.ContextMenu!, Rows.Of<BookmarkRow>(sender), place);
    }

    private void ShowRowMenu(BookmarkRow row, UIElement place)
    {
        var menu = new ContextMenu { PlacementTarget = place, Placement = PlacementMode.MousePoint };
        FillRowMenu(menu, row, place);
        menu.IsOpen = true;
    }

    private void FillRowMenu(ContextMenu menu, BookmarkRow row, UIElement place)
    {
        menu.Items.Clear();
        if (!row.IsFolder)
        {
            Add(menu, "Open", () => Open(row, inNewTab: false));
            Add(menu, "Open in new tab", () => Open(row, inNewTab: true));
            menu.Items.Add(new Separator());
        }
        // Later, because the closing menu would close the editor too
        Add(menu, "Edit", () => Dispatcher.BeginInvoke(() => EditorNeeded?.Invoke(place, Model.Edit(row)), DispatcherPriority.Background));
        Add(menu, "Remove", () => Model.Remove(row));
    }

    private void OnBarMenu(object sender, MouseButtonEventArgs e)
    {
        // The bookmarks have their own menu
        if (e.OriginalSource is not FrameworkElement { DataContext: BookmarksViewModel }) return;
        var menu = new ContextMenu { PlacementTarget = this };
        Add(menu, "New folder", () => Dispatcher.BeginInvoke(() => EditorNeeded?.Invoke(this, Model.AddFolder(null)), DispatcherPriority.Background));
        Add(menu, "Show all bookmarks", () => AllWanted?.Invoke(), "Ctrl+Shift+O");
        Add(menu, "Hide bookmarks bar", () => HideWanted?.Invoke(), "Ctrl+Shift+B");
        menu.IsOpen = true;
        e.Handled = true;
    }

    private static void Add(ContextMenu menu, string text, Action action, string keys = "")
    {
        var item = new MenuItem { Header = text, InputGestureText = keys };
        item.Click += (_, _) => action();
        menu.Items.Add(item);
    }
}
