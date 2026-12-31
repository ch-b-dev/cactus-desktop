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

    // Dragging a bookmark or folder to another place

    /// <param name="Next">What comes after the new place, or null at the end.</param>
    /// <param name="Folder">The folder to drop it into, instead of a place in the row.</param>
    /// <param name="Left">Where to show it, from the start of the row.</param>
    internal readonly record struct DropPlace(BookmarkRow? Next, BookmarkRow? Folder, double Left, double Width);

    private BookmarkRow? pressed;
    private double pressedAt;
    private DropPlace? drop;

    private void OnRowPressed(object sender, MouseButtonEventArgs e)
    {
        pressed = Rows.Of<BookmarkRow>(sender);
        pressedAt = e.GetPosition(List).X;
    }

    private void OnRowMouseMove(object sender, MouseEventArgs e)
    {
        if (pressed is null) return;
        if (e.LeftButton != MouseButtonState.Pressed)
        {
            pressed = null;
            return;
        }
        if (List.IsMouseCaptured || Math.Abs(e.GetPosition(List).X - pressedAt) < SystemParameters.MinimumHorizontalDragDistance * 2) return;
        // Takes the mouse away from the button, so it isn't clicked at the end
        var dragged = pressed;
        List.CaptureMouse();
        pressed = dragged;
    }

    private void OnDrag(object sender, MouseEventArgs e)
    {
        if (!List.IsMouseCaptured || pressed is null) return;
        drop = PlaceAt(pressed, e.GetPosition(List));
        List.Cursor = Cursors.Hand;
        DropLine.Visibility = drop is { Folder: null } ? Visibility.Visible : Visibility.Collapsed;
        DropFrame.Visibility = drop is { Folder: not null } ? Visibility.Visible : Visibility.Collapsed;
        if (drop is not { } place) return;
        DropLine.Margin = new Thickness(Math.Max(0, place.Left - 1.5), 4, 0, 4);
        DropFrame.Margin = new Thickness(place.Left, 0, 0, 0);
        DropFrame.Width = place.Width;
    }

    /// <summary>Null where a drop would change nothing: next to the old place, or far away from the bar.</summary>
    internal DropPlace? PlaceAt(BookmarkRow dragged, Point pointer)
    {
        if (panel is null || pointer.Y < -40 || pointer.Y > List.ActualHeight + 40) return null;
        var row = panel.Children.OfType<FrameworkElement>().Take(panel.ShownCount).ToList();
        if (row.Count == 0) return null;
        var from = row.FindIndex(place => ((BookmarkRow)place.DataContext).Entry.IsSameAs(dragged.Entry));
        for (var i = 0; i < row.Count; i++)
        {
            var left = row[i].TranslatePoint(default, List).X;
            var width = row[i].ActualWidth;
            var other = (BookmarkRow)row[i].DataContext;
            // The middle half of a folder means into it, and its edges next to it
            if (other.IsFolder && i != from && pointer.X >= left + width / 4 && pointer.X <= left + width * 3 / 4) return new DropPlace(null, other, left, width);
            if (pointer.X < left + width / 2) return i == from || i == from + 1 ? null : new DropPlace(other, null, left, 0);
        }
        if (from == row.Count - 1) return null;
        // In front of what doesn't fit, which is only in the menu
        var next = Model.RowsIn(null).Skip(row.Count).FirstOrDefault();
        return new DropPlace(next, null, row[^1].TranslatePoint(new Point(row[^1].ActualWidth, 0), List).X, 0);
    }

    internal void MoveTo(BookmarkRow dragged, DropPlace place)
    {
        if (place.Folder is { } folder) Model.MoveInto(dragged, folder);
        else Model.MoveBefore(dragged, place.Next);
    }

    private void OnDragEnd(object sender, MouseButtonEventArgs e)
    {
        var (dragged, place) = (pressed, drop);
        List.ReleaseMouseCapture();
        if (dragged is not null && place is { } found) MoveTo(dragged, found);
    }

    /// <summary>Also when another window comes in between. Then nothing moves.</summary>
    private void OnDragLost(object sender, MouseEventArgs e)
    {
        // The buttons inside report it too
        if (e.OriginalSource != List) return;
        pressed = null;
        drop = null;
        List.ClearValue(CursorProperty);
        DropLine.Visibility = Visibility.Collapsed;
        DropFrame.Visibility = Visibility.Collapsed;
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
