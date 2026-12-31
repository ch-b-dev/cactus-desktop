using System.Collections.ObjectModel;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Cactus.Core;
using Cactus.Core.Tabs;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Cactus.Desktop.ViewModels;

public enum TabSound
{
    None,
    Playing,
    Muted
}

public sealed partial class TabViewModel(long id) : ObservableObject
{
    private byte[]? iconData;

    public long Id { get; } = id;

    /// <summary>What screen readers say.</summary>
    public override string ToString() => Title;

    [ObservableProperty]
    public partial string Title { get; private set; } = "";

    [ObservableProperty]
    public partial bool IsSelected { get; private set; }

    /// <summary>Shown next to the selected tab.</summary>
    [ObservableProperty]
    public partial bool IsBeside { get; set; }

    [ObservableProperty]
    public partial bool IsLoading { get; private set; }

    /// <summary>Null when the site has none or the tab wasn't opened yet.</summary>
    [ObservableProperty]
    public partial ImageSource? Icon { get; private set; }

    [ObservableProperty]
    public partial TabSound Sound { get; private set; }

    /// <summary>The color of the group, or null.</summary>
    [ObservableProperty]
    public partial Brush? GroupBrush { get; private set; }

    public void Update(TabInfo tab, bool isSelected, TabGroup? group)
    {
        Title = tab.Url == StartPage.Url ? "New tab"
            : string.IsNullOrWhiteSpace(tab.Title) ? AddressInput.ToDisplay(tab.Url)
            : tab.Title;
        IsSelected = isSelected;
        GroupBrush = group is null ? null : GroupViewModel.BrushOf(group.Color);
    }

    public void UpdatePage(bool isLoading, byte[]? icon, TabSound sound)
    {
        IsLoading = isLoading;
        Sound = sound;
        if (icon == iconData) return;
        iconData = icon;
        Icon = icon is null ? null : Decode(icon);
    }

    private static BitmapImage? Decode(byte[] png)
    {
        try
        {
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.DecodePixelWidth = 32;
            image.StreamSource = new MemoryStream(png);
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch (Exception e) when (e is NotSupportedException or IOException or FormatException or ArgumentException)
        {
            return null;
        }
    }
}

/// <summary>The title of a group in front of its tabs.</summary>
public sealed partial class GroupViewModel(long id) : ObservableObject
{
    private static readonly SolidColorBrush[] Brushes = [.. GroupColor.All.Select(ThemeManager.ToBrush)];

    public long Id { get; } = id;

    /// <summary>What screen readers say.</summary>
    public override string ToString() => FullName;

    /// <summary>What the title shows. An unnamed open group only shows its color.</summary>
    [ObservableProperty]
    public partial string Label { get; private set; } = "";

    [ObservableProperty]
    public partial string FullName { get; private set; } = "";

    [ObservableProperty]
    public partial Brush? Brush { get; private set; }

    [ObservableProperty]
    public partial Brush? TextBrush { get; private set; }

    public static Brush BrushOf(int color) => Brushes[GroupColor.All.IndexOf(GroupColor.Get(color))];

    public static string NameOf(TabGroup group) => group.Name.Length > 0 ? group.Name : "Tab group";

    public void Update(TabGroup group, int count)
    {
        Label = !group.Collapsed ? group.Name : group.Name.Length > 0 ? $"{group.Name} ({count})" : $"({count})";
        FullName = $"{NameOf(group)}, {(count == 1 ? "1 tab" : $"{count} tabs")}{(group.Collapsed ? ", closed" : "")}";
        Brush = BrushOf(group.Color);
        TextBrush = ThemeManager.ToBrush(GroupColor.Get(group.Color).TextColor);
    }
}

/// <summary>The row of tabs and group titles at the top of a window.</summary>
public sealed partial class TabsViewModel : ObservableObject
{
    private readonly Dictionary<long, ObservableObject> known = [];

    public TabsViewModel(TabList tabs)
    {
        Tabs = tabs;
        tabs.Changed += (_, _) => Refresh();
        Refresh();
    }

    public TabList Tabs { get; }

    /// <summary>Tabs and group titles in the order of the row. The tabs of a closed group are missing.</summary>
    public ObservableCollection<ObservableObject> Items { get; } = [];

    /// <summary>The user wants to switch the sound of a tab on or off.</summary>
    public event Action<long>? MuteWanted;

    public void UpdatePage(long id, bool isLoading, byte[]? icon, TabSound sound = TabSound.None)
    {
        if (known.TryGetValue(id, out var item)) ((TabViewModel)item).UpdatePage(isLoading, icon, sound);
    }

    /// <summary>The user wants to see a tab next to the selected one, or to end that.</summary>
    public event Action<long>? SplitWanted;

    /// <summary>The tab that is shown next to the selected one, or null.</summary>
    public long? BesideId
    {
        get;
        set
        {
            field = value;
            foreach (var tab in known.Values.OfType<TabViewModel>()) tab.IsBeside = tab.Id == value;
        }
    }

    public void ToggleSplit(long id) => SplitWanted?.Invoke(id);

    public bool IsMuted(long id) => known.TryGetValue(id, out var item) && item is TabViewModel { Sound: TabSound.Muted };

    /// <summary>The color that the fewest groups have, so a new group looks different.</summary>
    public int NextColor() => Enumerable.Range(0, GroupColor.All.Length)
        .MinBy(color => Tabs.State.Groups.Count(group => GroupColor.Get(group.Color) == GroupColor.Get(color)));

    public void ToggleGroup(long id)
    {
        if (Tabs.State.FindGroup(id) is { } group) Tabs.ChangeGroup(group with { Collapsed = !group.Collapsed });
    }

    [RelayCommand]
    private void NewTab() => Tabs.Add(StartPage.Url);

    [RelayCommand]
    private void CloseTab(long id) => Tabs.Close(id);

    [RelayCommand]
    private void ToggleMute(long id) => MuteWanted?.Invoke(id);

    [RelayCommand]
    private void ReopenTab() => Tabs.Reopen();

    private void Refresh()
    {
        var state = Tabs.State;
        var row = new List<ObservableObject>();
        var alive = new HashSet<long>();
        long? lastGroup = null;
        foreach (var tab in state.Tabs)
        {
            var group = state.FindGroup(tab.GroupId);
            if (group is not null && group.Id != lastGroup)
            {
                var title = Get(group.Id, id => new GroupViewModel(id));
                title.Update(group, state.Tabs.Count(other => other.GroupId == group.Id));
                alive.Add(group.Id);
                row.Add(title);
            }
            lastGroup = group?.Id;
            var item = Get(tab.Id, id => new TabViewModel(id));
            item.Update(tab, tab.Id == state.SelectedId, group);
            alive.Add(tab.Id);
            // The tab in use stays visible, also in a closed group
            if (group is not { Collapsed: true } || item.IsSelected) row.Add(item);
        }
        foreach (var id in known.Keys.Where(id => !alive.Contains(id)).ToList()) known.Remove(id);
        Show(row);
    }

    private T Get<T>(long id, Func<long, T> create) where T : ObservableObject
    {
        if (!known.TryGetValue(id, out var item)) known[id] = item = create(id);
        return (T)item;
    }

    /// <summary>Only touches what changed, so the other tabs keep their place on the screen.</summary>
    private void Show(List<ObservableObject> row)
    {
        for (var i = Items.Count - 1; i >= 0; i--)
        {
            if (!row.Contains(Items[i])) Items.RemoveAt(i);
        }
        for (var i = 0; i < row.Count; i++)
        {
            var old = Items.IndexOf(row[i]);
            if (old < 0) Items.Insert(i, row[i]);
            else if (old != i) Items.Move(old, i);
        }
    }
}
