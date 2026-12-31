using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Cactus.Core;
using Cactus.Core.Tabs;
using Cactus.Desktop.ViewModels;

namespace Cactus.Desktop.Views;

public sealed record GroupColorOption(string Name, Brush Brush);

public partial class TabStrip : UserControl
{
    // Below this, a tab has no room for its close button
    private const double NarrowTab = 90;

    // The new tab button, and some free space to move the window with
    private const double Reserved = 36 + 60;

    public static readonly DependencyProperty RoomProperty =
        DependencyProperty.Register(nameof(Room), typeof(double), typeof(TabStrip));

    // The new tab button below the list
    private const double ReservedBelow = 40;

    public static readonly DependencyProperty IsVerticalProperty = DependencyProperty.Register(
        nameof(IsVertical), typeof(bool), typeof(TabStrip), new PropertyMetadata(false, (strip, _) => ((TabStrip)strip).UpdateDirection()));

    /// <summary>A list on the left side of the window, instead of a row at the top.</summary>
    public bool IsVertical
    {
        get => (bool)GetValue(IsVerticalProperty);
        set => SetValue(IsVerticalProperty, value);
    }

    private void UpdateDirection()
    {
        var all = IsVertical ? 3 : 1;
        Grid.SetColumnSpan(Scroller, all);
        ListRow.Height = IsVertical ? GridLength.Auto : new GridLength(1, GridUnitType.Star);
        FreeRow.Height = IsVertical ? new GridLength(1, GridUnitType.Star) : GridLength.Auto;
        Scroller.HorizontalScrollBarVisibility = IsVertical ? ScrollBarVisibility.Disabled : ScrollBarVisibility.Hidden;
        Scroller.VerticalScrollBarVisibility = IsVertical ? ScrollBarVisibility.Hidden : ScrollBarVisibility.Disabled;
        Grid.SetColumn(AddButton, IsVertical ? 0 : 1);
        Grid.SetRow(AddButton, IsVertical ? 1 : 0);
        AddButton.Margin = IsVertical ? new Thickness(6, 4, 0, 0) : new Thickness(2, 0, 2, 0);
        UpdateRoom(new Size(Row.ActualWidth, Row.ActualHeight));
    }

    private void UpdateRoom(Size size)
    {
        Room = Math.Max(0, size.Width - Reserved);
        Scroller.MaxWidth = IsVertical ? double.PositiveInfinity : Room;
        Scroller.MaxHeight = IsVertical ? Math.Max(0, size.Height - ReservedBelow) : double.PositiveInfinity;
    }

    private double Along(Point point) => IsVertical ? point.Y : point.X;

    private TabViewModel? pressed;
    private double pressedAt;
    private long editedGroup;
    private bool fillingEditor;

    public TabStrip()
    {
        InitializeComponent();
        GroupColors.ItemsSource = Enumerable.Range(0, GroupColor.All.Length)
            .Select(color => new GroupColorOption($"Color {color + 1}", GroupViewModel.BrushOf(color))).ToList();
        DataContextChanged += (_, _) => Model.Tabs.Changed += (_, _) => ShowSelected();
    }

    /// <summary>The width that the tabs can use.</summary>
    public double Room
    {
        get => (double)GetValue(RoomProperty);
        set => SetValue(RoomProperty, value);
    }

    private TabsViewModel Model => (TabsViewModel)DataContext;

    private void OnRowSize(object sender, SizeChangedEventArgs e)
    {
        UpdateRoom(e.NewSize);
        ShowSelected();
    }

    private void OnTabSize(object sender, SizeChangedEventArgs e) =>
        ((Border)sender).Tag = e.NewSize.Width < NarrowTab ? "Narrow" : null;

    private void OnWheel(object sender, MouseWheelEventArgs e)
    {
        if (IsVertical) return;
        Scroller.ScrollToHorizontalOffset(Scroller.HorizontalOffset - e.Delta);
        e.Handled = true;
    }

    /// <summary>With very many tabs, the selected one can be outside.</summary>
    private void ShowSelected() => Dispatcher.BeginInvoke(() =>
    {
        var selected = Model.Items.OfType<TabViewModel>().FirstOrDefault(tab => tab.IsSelected);
        if (selected is not null && pressed is null && Scroller.ScrollableWidth + Scroller.ScrollableHeight > 0)
            (List.ItemContainerGenerator.ContainerFromItem(selected) as FrameworkElement)?.BringIntoView();
    }, DispatcherPriority.Background);

    // Selecting and dragging tabs

    private void OnTabDown(object sender, MouseButtonEventArgs e)
    {
        pressed = (TabViewModel)((FrameworkElement)sender).DataContext;
        pressedAt = Along(e.GetPosition(List));
        Model.Tabs.Select(pressed.Id);
        e.Handled = true;
    }

    private void OnTabUp(object sender, MouseButtonEventArgs e)
    {
        if (e.ChangedButton != MouseButton.Middle) return;
        Model.Tabs.Close(((TabViewModel)((FrameworkElement)sender).DataContext).Id);
        e.Handled = true;
    }

    private void OnDrag(object sender, MouseEventArgs e)
    {
        if (pressed is null) return;
        if (e.LeftButton != MouseButtonState.Pressed)
        {
            pressed = null;
            return;
        }
        var x = Along(e.GetPosition(List));
        if (!List.IsMouseCaptured)
        {
            if (Math.Abs(x - pressedAt) < SystemParameters.MinimumHorizontalDragDistance) return;
            List.CaptureMouse();
        }
        DragTo(pressed, x);
    }

    /// <summary>A neighbour makes room as soon as the pointer passes its middle.</summary>
    private void DragTo(TabViewModel dragged, double x)
    {
        var row = Model.Items;
        var from = row.IndexOf(dragged);
        for (var i = 0; i < row.Count; i++)
        {
            if (i == from || row[i] is not TabViewModel other) continue;
            if (List.ItemContainerGenerator.ContainerFromIndex(i) is not FrameworkElement place) continue;
            var left = Along(place.TranslatePoint(default, List));
            var length = IsVertical ? place.ActualHeight : place.ActualWidth;
            if (x < left || x > left + length) continue;
            var middle = left + length / 2;
            if (i > from ? x > middle : x < middle)
                Model.Tabs.Move(dragged.Id, Model.Tabs.State.Tabs.FindIndex(tab => tab.Id == other.Id));
            return;
        }
    }

    private void OnDragEnd(object sender, MouseButtonEventArgs e)
    {
        pressed = null;
        List.ReleaseMouseCapture();
    }

    private void OnDragLost(object sender, MouseEventArgs e) => pressed = null;

    // The menu of a tab

    private void OnTabMenu(object sender, MouseButtonEventArgs e)
    {
        var place = (FrameworkElement)sender;
        var id = ((TabViewModel)place.DataContext).Id;
        var tabs = Model.Tabs;
        if (tabs.State.Find(id) is not { } tab) return;
        e.Handled = true;

        var menu = new ContextMenu { PlacementTarget = place };
        void Add(string text, Action action, string? keys = null, bool enabled = true)
        {
            // In a header, an underscore would mark a shortcut letter
            var item = new MenuItem { Header = text.Replace("_", "__"), InputGestureText = keys ?? "", IsEnabled = enabled };
            item.Click += (_, _) => action();
            menu.Items.Add(item);
        }

        Add("Duplicate", () => tabs.Add(tab.Url, parentId: id));
        var isSelected = id == tabs.State.SelectedId;
        Add(Model.BesideId is { } beside && (isSelected || id == beside) ? "Close split view" : isSelected ? "Split view" : "Show next to the open tab",
            () => Model.ToggleSplit(id), isSelected ? "Ctrl+Shift+E" : null);
        Add(Model.IsMuted(id) ? "Unmute tab" : "Mute tab", () => Model.ToggleMuteCommand.Execute(id), id == tabs.State.SelectedId ? "Ctrl+M" : null);
        Add("New group", () => EditGroup(tabs.AddToNewGroup(id, "", Model.NextColor()).Id));
        foreach (var group in tabs.State.Groups.Where(group => group.Id != tab.GroupId))
            Add($"Move to {(group.Name.Length > 0 ? group.Name : $"tab group {tabs.State.Groups.IndexOf(group) + 1}")}", () => tabs.SetGroup(id, group.Id));
        if (tab.GroupId is not null) Add("Remove from group", () => tabs.SetGroup(id, null));
        Add("Reopen closed tab", () => tabs.Reopen(), "Ctrl+Shift+T", tabs.CanReopen);
        Add("Close other tabs", () => tabs.CloseOthers(id), enabled: tabs.State.Tabs.Count > 1);
        Add("Close tab", () => tabs.Close(id), "Ctrl+W");
        menu.IsOpen = true;
    }

    // Groups

    private void OnGroupClick(object sender, RoutedEventArgs e) =>
        Model.ToggleGroup(((GroupViewModel)((FrameworkElement)sender).DataContext).Id);

    private void OnGroupMenu(object sender, MouseButtonEventArgs e)
    {
        EditGroup(((GroupViewModel)((FrameworkElement)sender).DataContext).Id);
        e.Handled = true;
    }

    /// <summary>Opens the editor below the title of the group, once that is on the screen.</summary>
    private void EditGroup(long id) => Dispatcher.BeginInvoke(() =>
    {
        if (Model.Tabs.State.FindGroup(id) is not { } group) return;
        var title = Model.Items.OfType<GroupViewModel>().First(item => item.Id == id);
        editedGroup = id;
        fillingEditor = true;
        GroupName.Text = group.Name;
        GroupColors.SelectedIndex = GroupColor.All.IndexOf(GroupColor.Get(group.Color));
        fillingEditor = false;
        GroupEditor.PlacementTarget = List.ItemContainerGenerator.ContainerFromItem(title) as UIElement ?? List;
        GroupEditor.IsOpen = true;
        PageKeyboard.Take(this);
        GroupName.Focus();
        GroupName.SelectAll();
    }, DispatcherPriority.Loaded);

    private void OnGroupEdited(object sender, RoutedEventArgs e)
    {
        if (fillingEditor || Model.Tabs.State.FindGroup(editedGroup) is not { } group) return;
        Model.Tabs.ChangeGroup(group with { Name = GroupName.Text.Trim(), Color = Math.Max(0, GroupColors.SelectedIndex) });
    }

    private void OnGroupNameKey(object sender, KeyEventArgs e)
    {
        if (e.Key is not (Key.Enter or Key.Escape)) return;
        GroupEditor.IsOpen = false;
        e.Handled = true;
    }

    private void OnEditorClosed(object? sender, EventArgs e) => editedGroup = 0;

    private void OnNewTabInGroup(object sender, RoutedEventArgs e) => FinishEditing(id => Model.Tabs.Add(StartPage.Url, groupId: id));

    private void OnUngroup(object sender, RoutedEventArgs e) => FinishEditing(Model.Tabs.RemoveGroup);

    private void OnCloseGroup(object sender, RoutedEventArgs e) => FinishEditing(Model.Tabs.CloseGroup);

    private void FinishEditing(Action<long> action)
    {
        var id = editedGroup;
        GroupEditor.IsOpen = false;
        action(id);
    }
}
