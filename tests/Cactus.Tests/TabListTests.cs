using Cactus.Core;
using Cactus.Core.Tabs;

namespace Cactus.Tests;

public class TabListTests
{
    private readonly TabList tabs = new(new IdSource());

    private string Row => string.Join(" ", tabs.State.Tabs.Select(tab =>
        tab.Url + (tab.GroupId is { } group ? ":" + tabs.State.FindGroup(group)!.Name : "")));

    private string? Selected => tabs.State.Selected?.Url;

    private long Id(string url) => tabs.State.Tabs.First(tab => tab.Url == url).Id;

    private void Open(params string[] urls)
    {
        foreach (var url in urls) tabs.Add(url);
    }

    [Fact]
    public void LinksOpenNextToTheirPageInTheOrderOfTheClicks()
    {
        Open("a", "b");
        tabs.Add("a1", parentId: Id("a"), inBackground: true);
        tabs.Add("a2", parentId: Id("a"), inBackground: true);
        Assert.Equal("a a1 a2 b", Row);
        Assert.Equal("b", Selected);
    }

    [Fact]
    public void ClosingGoesBackToTheOpenerOrElseTheNearest()
    {
        Open("a", "b", "c");
        tabs.Add("a1", parentId: Id("a"));
        tabs.Select(Id("a1"));
        tabs.Close(Id("a1"));
        Assert.Equal("a", Selected);
        tabs.Select(Id("b"));
        tabs.Close(Id("b"));
        Assert.Equal("c", Selected);
        tabs.Close(Id("c"));
        Assert.Equal("a", Selected);
        tabs.Close(Id("a"));
        Assert.Null(Selected);
        Assert.Empty(tabs.State.Tabs);
    }

    [Fact]
    public void ClosingAnotherTabKeepsTheSelection()
    {
        Open("a", "b", "c");
        tabs.Close(Id("a"));
        Assert.Equal("c", Selected);
    }

    [Fact]
    public void ClosedTabsComeBackInTheirPlace()
    {
        Open("a", "b", "c");
        tabs.AddToNewGroup(Id("b"), "g", 0);
        tabs.SetGroup(Id("c"), tabs.State.Groups[0].Id);
        tabs.Close(Id("b"));
        tabs.Close(Id("a"));
        tabs.Reopen();
        Assert.Equal("a c:g", Row);
        tabs.Reopen();
        Assert.Equal("a b:g c:g", Row);
        Assert.Equal("b", Selected);
        Assert.Null(tabs.Reopen());
    }

    [Fact]
    public void AReopenedTabDoesNotSplitAGroup()
    {
        Open("a", "x", "b");
        tabs.Close(Id("x"));
        var group = tabs.AddToNewGroup(Id("a"), "g", 0);
        tabs.SetGroup(Id("b"), group.Id);
        tabs.Reopen();
        Assert.Equal("a:g b:g x", Row);
    }

    [Fact]
    public void SwitchingGoesAround()
    {
        Open("a", "b", "c");
        tabs.SelectNext(1);
        Assert.Equal("a", Selected);
        tabs.SelectNext(-1);
        Assert.Equal("c", Selected);
        tabs.SelectAt(1);
        tabs.SelectAt(7);
        Assert.Equal("b", Selected);
    }

    [Fact]
    public void GroupedTabsStayTogether()
    {
        Open("a", "b", "c", "d");
        var group = tabs.AddToNewGroup(Id("a"), "g", 0);
        tabs.SetGroup(Id("c"), group.Id);
        Assert.Equal("a:g c:g b d", Row);
        tabs.Add("e", groupId: group.Id);
        Assert.Equal("a:g c:g e:g b d", Row);
        tabs.SetGroup(Id("a"), null);
        Assert.Equal("a c:g e:g b d", Row);
        tabs.SetGroup(Id("c"), null);
        Assert.Equal("a c e:g b d", Row);
    }

    [Fact]
    public void DraggingJoinsAndLeavesGroups()
    {
        Open("a", "b", "c", "d");
        var group = tabs.AddToNewGroup(Id("a"), "g", 0);
        tabs.SetGroup(Id("b"), group.Id);
        tabs.Move(Id("d"), 1);
        Assert.Equal("a:g d:g b:g c", Row);
        tabs.Move(Id("d"), 3);
        Assert.Equal("a:g b:g c d", Row);
        tabs.Move(Id("a"), 1);
        Assert.Equal("b:g a:g c d", Row);
    }

    [Fact]
    public void AGroupOfOneCanBeDragged()
    {
        Open("a", "b", "c");
        tabs.AddToNewGroup(Id("a"), "g", 0);
        tabs.Move(Id("a"), 99);
        Assert.Equal("b c a:g", Row);
    }

    [Fact]
    public void EmptyGroupsDisappear()
    {
        Open("a", "b");
        var group = tabs.AddToNewGroup(Id("a"), "g", 0);
        tabs.CloseGroup(group.Id);
        Assert.Empty(tabs.State.Groups);
        tabs.AddToNewGroup(Id("b"), "h", 0);
        tabs.RemoveGroup(tabs.State.Groups[0].Id);
        Assert.Empty(tabs.State.Groups);
        Assert.Equal("b", Row);
    }

    [Fact]
    public void DamagedStatesAreRepaired()
    {
        var state = new TabState(
            [new(1, "https://a/", "", GroupId: 7), new(2, "javascript:alert(1)", "", GroupId: 99), new(3, "https://c/", "", GroupId: 7)],
            [new(7, "g", -3), new(8, "empty", 0)], SelectedId: 55);
        var repaired = new TabList(new IdSource(100), state).State;
        Assert.Equal(["https://a/", "https://c/", StartPage.Url], repaired.Tabs.Select(tab => tab.Url));
        Assert.Equal([7, 7, null], repaired.Tabs.Select(tab => tab.GroupId));
        Assert.Single(repaired.Groups);
        Assert.Equal(1, repaired.SelectedId);
        Assert.Contains(GroupColor.Get(-3), GroupColor.All);
    }

    /// <summary>Random actions must never break the rules that the interface relies on.</summary>
    [Fact]
    public void TheRulesAlwaysHold()
    {
        var random = new Random(7);
        for (var step = 0; step < 5000; step++)
        {
            var state = tabs.State;
            var some = state.Tabs.Count == 0 ? 0 : state.Tabs[random.Next(state.Tabs.Count)].Id;
            var group = state.Groups.Count == 0 ? (long?)null : state.Groups[random.Next(state.Groups.Count)].Id;
            switch (random.Next(11))
            {
                case 0 or 1: tabs.Add($"t{step}", random.Next(2) == 0 ? some : null, inBackground: random.Next(2) == 0); break;
                case 2: tabs.Close(some); break;
                case 3: tabs.Move(some, random.Next(-1, state.Tabs.Count + 2)); break;
                case 4: tabs.AddToNewGroup(some, $"g{step}", step); break;
                case 5 or 6: tabs.SetGroup(some, group); break;
                case 7: tabs.Reopen(); break;
                case 8: tabs.SetGroup(some, null); break;
                case 9: tabs.Add($"t{step}", groupId: group); break;
                case 10: if (group is { } id && step % 5 == 0) tabs.RemoveGroup(id); break;
            }
            state = tabs.State;
            Assert.Equal(state.Tabs.Count, state.Tabs.Select(tab => tab.Id).Distinct().Count());
            Assert.Equal(state.Tabs.Count == 0, state.Selected is null);
            // Neighbours with the same group count once, so a group in two pieces would appear twice
            var pieces = state.Tabs.Select(tab => tab.GroupId).Where((id, i) => i == 0 || state.Tabs[i - 1].GroupId != id)
                .OfType<long>().ToList();
            Assert.Equal(pieces.Distinct(), pieces);
            Assert.Equal(pieces.Order(), state.Groups.Select(item => item.Id).Order());
        }
    }
}
