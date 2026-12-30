using System.Collections.Immutable;

namespace Cactus.Core.Tabs;

/// <param name="ParentId">The tab that opened this one.</param>
public sealed record TabInfo(long Id, string Url, string Title, long? ParentId = null, long? GroupId = null);

/// <param name="Color">A place in <see cref="GroupColor.All"/>, as on Android.</param>
public sealed record TabGroup(long Id, string Name, int Color, bool Collapsed = false);

/// <summary>The tabs of one window, in order. The tabs of a group are always next to each other.</summary>
public sealed record TabState(ImmutableList<TabInfo> Tabs, ImmutableList<TabGroup> Groups, long? SelectedId)
{
    public static readonly TabState Empty = new([], [], null);

    public TabInfo? Selected => Find(SelectedId);

    public TabInfo? Find(long? id) => id is null ? null : Tabs.Find(tab => tab.Id == id);

    public TabGroup? FindGroup(long? id) => id is null ? null : Groups.Find(group => group.Id == id);
}

public static class GroupColor
{
    /// <summary>The same colors in the same order as in Cactus for Android.</summary>
    public static ImmutableArray<Rgb> All { get; } =
        [.. new[] { "2EAD5B", "3B82F6", "9B5DE5", "E5484D", "E58A00", "0FA3A3" }.Select(Rgb.Parse)];

    public static Rgb Get(int color) => All[(color % All.Length + All.Length) % All.Length];
}
