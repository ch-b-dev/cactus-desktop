using System.Collections.Immutable;

namespace Cactus.Core.Tabs;

/// <summary>The tabs of one window and the rules for them. Use it on one thread only.</summary>
public sealed class TabList(IdSource ids, TabState? restored = null)
{
    private const int MaxClosed = 25;
    private readonly List<(TabInfo Tab, int Index)> closed = [];

    public TabState State { get; private set; } = Repair(restored ?? TabState.Empty);

    public event EventHandler? Changed;

    public bool CanReopen => closed.Count > 0;

    /// <summary>Opens a tab next to the one that opened it, at the end of a group, or else at the end.</summary>
    public TabInfo Add(string url, long? parentId = null, long? groupId = null, bool inBackground = false)
    {
        var parent = State.Tabs.FindIndex(tab => tab.Id == parentId);
        var tab = new TabInfo(ids.Next(), url, "",
            parent < 0 ? null : parentId, State.FindGroup(groupId)?.Id ?? (parent < 0 ? null : State.Tabs[parent].GroupId));
        var index = State.Tabs.Count;
        if (parent >= 0)
        {
            // After the tabs that the same page opened before, so they stay in the order of the clicks
            index = parent + 1;
            while (index < State.Tabs.Count && State.Tabs[index].ParentId == parentId) index++;
        }
        Insert(tab, index, select: !inBackground || State.Selected is null);
        return tab;
    }

    public void Select(long id)
    {
        if (State.Find(id) is not null) Set(State with { SelectedId = id });
    }

    /// <summary>Selects the next tab, or the previous one with -1. It goes around at the ends.</summary>
    public void SelectNext(int step)
    {
        var count = State.Tabs.Count;
        if (count == 0) return;
        var index = State.Tabs.FindIndex(tab => tab.Id == State.SelectedId);
        Select(State.Tabs[((index + step) % count + count) % count].Id);
    }

    public void SelectAt(int index)
    {
        if (index >= 0 && index < State.Tabs.Count) Select(State.Tabs[index].Id);
    }

    /// <summary>The page has a new address or title.</summary>
    public void Update(long id, string url, string title)
    {
        var index = State.Tabs.FindIndex(tab => tab.Id == id);
        if (index < 0) return;
        Set(State with { Tabs = State.Tabs.SetItem(index, State.Tabs[index] with { Url = url, Title = title }) });
    }

    public void Close(long id) => Close([id]);

    public void CloseOthers(long id) => Close([.. State.Tabs.Select(tab => tab.Id).Where(other => other != id)]);

    public void CloseGroup(long groupId) =>
        Close([.. State.Tabs.Where(tab => tab.GroupId == groupId).Select(tab => tab.Id)]);

    private void Close(ImmutableHashSet<long> closing)
    {
        var before = State;
        for (var index = 0; index < before.Tabs.Count; index++)
        {
            if (closing.Contains(before.Tabs[index].Id)) closed.Add((before.Tabs[index], index));
        }
        if (closed.Count > MaxClosed) closed.RemoveRange(0, closed.Count - MaxClosed);

        var left = before.Tabs.RemoveAll(tab => closing.Contains(tab.Id));
        var selected = before.SelectedId;
        if (before.Selected is { } current && closing.Contains(current.Id))
        {
            // The tab that opened this one, or else the nearest
            var index = before.Tabs.IndexOf(current);
            selected = (left.Find(tab => tab.Id == current.ParentId)
                ?? before.Tabs.Skip(index).FirstOrDefault(left.Contains)
                ?? left.LastOrDefault())?.Id;
        }
        Set(before with { Tabs = left, SelectedId = selected });
    }

    /// <summary>Opens the tab again that was closed last. It has a new number, and its old group if that still exists.</summary>
    public TabInfo? Reopen()
    {
        if (closed.Count == 0) return null;
        var (old, index) = closed[^1];
        closed.RemoveAt(closed.Count - 1);
        var tab = old with { Id = ids.Next(), GroupId = State.FindGroup(old.GroupId)?.Id };
        Insert(tab, index, select: true);
        return tab;
    }

    /// <summary>
    /// Moves a tab to a place in the row. Between two tabs of a group it joins that group, and away from its own
    /// group it leaves it.
    /// </summary>
    public void Move(long id, int index)
    {
        if (State.Find(id) is not { } tab) return;
        var others = State.Tabs.Remove(tab);
        index = Math.Clamp(index, 0, others.Count);
        var left = index > 0 ? others[index - 1].GroupId : null;
        var right = index < others.Count ? others[index].GroupId : null;
        var isAlone = others.TrueForAll(other => other.GroupId != tab.GroupId);
        var group = left is not null && left == right ? left
            : tab.GroupId is not null && (isAlone || left == tab.GroupId || right == tab.GroupId) ? tab.GroupId
            : null;
        Set(State with { Tabs = others.Insert(index, tab with { GroupId = group }) });
    }

    public TabGroup AddToNewGroup(long tabId, string name, int color)
    {
        var group = new TabGroup(ids.Next(), name, color);
        if (State.Find(tabId) is { } tab) Regroup(tab, State with { Groups = State.Groups.Add(group) }, group.Id);
        return group;
    }

    /// <summary>Moves a tab to a group, or out of its group with null.</summary>
    public void SetGroup(long tabId, long? groupId)
    {
        if (State.Find(tabId) is not { } tab || tab.GroupId == groupId) return;
        if (groupId is not null && State.FindGroup(groupId) is null) return;
        Regroup(tab, State, groupId);
    }

    public void ChangeGroup(TabGroup group)
    {
        var index = State.Groups.FindIndex(other => other.Id == group.Id);
        if (index >= 0) Set(State with { Groups = State.Groups.SetItem(index, group) });
    }

    /// <summary>Keeps the tabs.</summary>
    public void RemoveGroup(long groupId) => Set(State with
    {
        Tabs = [.. State.Tabs.Select(tab => tab.GroupId == groupId ? tab with { GroupId = null } : tab)]
    });

    private void Regroup(TabInfo tab, TabState state, long? groupId)
    {
        var index = state.Tabs.IndexOf(tab);
        var others = state.Tabs.RemoveAt(index);
        var moved = tab with { GroupId = groupId };
        Set(state with { Tabs = others.Insert(PlaceFor(moved, index, others), moved) });
    }

    private void Insert(TabInfo tab, int index, bool select) => Set(State with
    {
        Tabs = State.Tabs.Insert(PlaceFor(tab, index, State.Tabs), tab),
        SelectedId = select ? tab.Id : State.SelectedId
    });

    /// <summary>The nearest allowed place: at its own group, and never in the middle of another one.</summary>
    private static int PlaceFor(TabInfo tab, int index, ImmutableList<TabInfo> others)
    {
        index = Math.Clamp(index, 0, others.Count);
        var first = tab.GroupId is null ? -1 : others.FindIndex(other => other.GroupId == tab.GroupId);
        if (first >= 0)
        {
            var end = others.FindLastIndex(other => other.GroupId == tab.GroupId) + 1;
            return index >= first && index <= end ? index : end;
        }
        while (index > 0 && index < others.Count &&
               others[index].GroupId is { } group && others[index - 1].GroupId == group) index++;
        return index;
    }

    private void Set(TabState state)
    {
        var used = state.Tabs.Select(tab => tab.GroupId).ToHashSet();
        if (!state.Groups.TrueForAll(group => used.Contains(group.Id)))
            state = state with { Groups = state.Groups.RemoveAll(group => !used.Contains(group.Id)) };
        if (state == State) return;
        State = state;
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Saved tabs can come from another version, so nothing about them is taken for granted.</summary>
    private static TabState Repair(TabState saved)
    {
        var tabs = ImmutableList<TabInfo>.Empty;
        foreach (var tab in saved.Tabs)
        {
            var known = tab with
            {
                Url = AddressInput.IsWebUrl(tab.Url) ? tab.Url : StartPage.Url,
                GroupId = saved.FindGroup(tab.GroupId)?.Id
            };
            tabs = tabs.Insert(PlaceFor(known, tabs.Count, tabs), known);
        }
        return new TabState(
            tabs,
            saved.Groups.RemoveAll(group => !tabs.Exists(tab => tab.GroupId == group.Id)),
            tabs.Find(tab => tab.Id == saved.SelectedId)?.Id ?? tabs.FirstOrDefault()?.Id);
    }
}
