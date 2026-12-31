using System.Collections.Specialized;
using Cactus.Core;
using Cactus.Core.Tabs;
using Cactus.Desktop.ViewModels;

namespace Cactus.Tests;

public class TabsViewModelTests
{
    private readonly TabList tabs = new(new IdSource());
    private readonly TabsViewModel row;

    public TabsViewModelTests() => row = new TabsViewModel(tabs);

    private string Shown => string.Join(" ", row.Items.Select(item => item switch
    {
        GroupViewModel group => $"[{group.Label}]",
        TabViewModel tab => tab.Title + (tab.IsSelected ? "*" : ""),
        _ => "?"
    }));

    [Fact]
    public void ClosedGroupsOnlyShowTheirTitleAndTheTabInUse()
    {
        var a = tabs.Add("https://a/");
        var b = tabs.Add("https://b/");
        tabs.Add(StartPage.Url);
        var group = tabs.AddToNewGroup(a.Id, "Work", 1);
        tabs.SetGroup(b.Id, group.Id);
        Assert.Equal("[Work] a b New tab*", Shown);
        row.ToggleGroup(group.Id);
        Assert.Equal("[Work (2)] New tab*", Shown);
        tabs.Select(b.Id);
        Assert.Equal("[Work (2)] b* New tab", Shown);
        row.ToggleGroup(group.Id);
        Assert.Equal("[Work] a b* New tab", Shown);
    }

    [Fact]
    public void ATitleChangeDoesNotRebuildTheRow()
    {
        var a = tabs.Add("https://a/");
        tabs.Add("https://b/");
        var changes = new List<NotifyCollectionChangedAction>();
        row.Items.CollectionChanged += (_, e) => changes.Add(e.Action);
        tabs.Update(a.Id, "https://a/", "Title");
        Assert.Empty(changes);
        Assert.Equal("Title b*", Shown);
        tabs.Move(a.Id, 1);
        Assert.Equal([NotifyCollectionChangedAction.Move], changes);
        Assert.Equal("b* Title", Shown);
    }

    [Fact]
    public void AnUnusableIconIsIgnored()
    {
        var a = tabs.Add("https://a/");
        row.UpdatePage(a.Id, false, [1, 2, 3]);
        Assert.Null(((TabViewModel)row.Items[0]).Icon);
        tabs.Close(a.Id);
        row.UpdatePage(a.Id, true, null);
        Assert.Empty(row.Items);
    }

    [Fact]
    public void ATabShowsItsSoundAndAsksToMute()
    {
        var a = tabs.Add("https://a/");
        var asked = new List<long>();
        row.MuteWanted += asked.Add;
        row.UpdatePage(a.Id, false, null, TabSound.Playing);
        Assert.Equal(TabSound.Playing, ((TabViewModel)row.Items[0]).Sound);
        Assert.False(row.IsMuted(a.Id));
        row.ToggleMuteCommand.Execute(a.Id);
        Assert.Equal([a.Id], asked);
        row.UpdatePage(a.Id, false, null, TabSound.Muted);
        Assert.True(row.IsMuted(a.Id));
    }

    [Fact]
    public void NewGroupsGetDifferentColors()
    {
        var colors = Enumerable.Range(0, 6).Select(i => tabs.AddToNewGroup(tabs.Add($"https://{i}/").Id, "", row.NextColor()).Color);
        Assert.Equal(6, colors.Distinct().Count());
    }
}
