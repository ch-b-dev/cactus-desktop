using Cactus.Core;
using Cactus.Core.Library;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Cactus.Desktop.ViewModels;

public enum CommandKind
{
    Tab,
    Command,
    Bookmark,
    History,
    Search
}

/// <summary>A line in the command box.</summary>
/// <param name="detail">The address of a page, or the keys of a command.</param>
/// <param name="words">Other words that find it.</param>
public sealed partial class CommandItem(CommandKind kind, string title, string detail, Action run, string words = "") : ObservableObject
{
    public CommandKind Kind => kind;
    public string Title => title;
    public string Detail => detail;
    public Action Run => run;

    [ObservableProperty]
    public partial bool IsSelected { get; set; }

    /// <summary>What screen readers say.</summary>
    public override string ToString() => kind switch
    {
        CommandKind.Tab => $"Open tab: {title}",
        CommandKind.Bookmark => $"Bookmark: {title}",
        CommandKind.History => $"History: {title}",
        _ => title
    };

    /// <summary>How well it fits, or 0 if a word is missing.</summary>
    public int Score(IReadOnlyList<string> typed)
    {
        var score = 1;
        foreach (var word in typed)
        {
            var place = title.IndexOf(word, StringComparison.CurrentCultureIgnoreCase);
            if (place == 0) score += 4;
            else if (place > 0 && !char.IsLetterOrDigit(title[place - 1])) score += 3;
            else if (place > 0) score += 2;
            else if (detail.Contains(word, StringComparison.CurrentCultureIgnoreCase) || words.Contains(word, StringComparison.CurrentCultureIgnoreCase)) score++;
            else return 0;
        }
        return score;
    }
}

/// <summary>Finds open tabs, commands, bookmarks and pages of the history while the user types.</summary>
/// <param name="collect">The open tabs and all commands, asked each time the box opens.</param>
/// <param name="open">Opens an address in the current tab.</param>
public sealed partial class CommandBoxViewModel(
    LibraryService library, SettingsService settings, bool isPrivate, Func<IReadOnlyList<CommandItem>> collect, Action<string> open) : ObservableObject
{
    private const int MaxOfKind = 5;
    private const int MaxAtStart = 9;
    private const int Candidates = 30;

    private IReadOnlyList<CommandItem> known = [];
    private int asked;

    [ObservableProperty]
    public partial bool IsOpen { get; private set; }

    [ObservableProperty]
    public partial string Text { get; set; } = "";

    [ObservableProperty]
    public partial IReadOnlyList<CommandItem> Items { get; private set; } = [];

    public CommandItem? Selected => Items.FirstOrDefault(item => item.IsSelected);

    public void Open()
    {
        known = collect();
        IsOpen = true;
        if (Text.Length > 0) Text = "";
        else _ = FindAsync("");
    }

    [RelayCommand]
    public void Close()
    {
        asked++;
        IsOpen = false;
        Items = [];
        known = [];
    }

    /// <summary>Goes through the list, and around at its ends.</summary>
    public void Move(int step)
    {
        if (Items.Count == 0) return;
        var old = Selected is { } selected ? Items.ToList().IndexOf(selected) : -1;
        Select(((old + step) % Items.Count + Items.Count) % Items.Count);
    }

    [RelayCommand]
    private void Run(CommandItem? item)
    {
        if ((item ?? Selected) is not { } chosen) return;
        // First, because the command can need the keyboard
        Close();
        chosen.Run();
    }

    partial void OnTextChanged(string value)
    {
        if (IsOpen) _ = FindAsync(value);
    }

    internal async Task FindAsync(string text)
    {
        var mine = ++asked;
        var words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (words.Length == 0)
        {
            Show([.. known.Where(item => item.Kind == CommandKind.Tab).Take(MaxAtStart / 2), .. known.Where(item => item.Kind == CommandKind.Command).Take(MaxAtStart / 2 + 1)]);
            return;
        }
        var pages = library.Bookmarks.Search(words[0]).Select(bookmark => ToPage(CommandKind.Bookmark, bookmark.Url, bookmark.Name));
        var found = Best(known.Where(item => item.Kind == CommandKind.Tab)).Concat(Best(known.Where(item => item.Kind == CommandKind.Command))).Concat(Best(pages)).ToList();
        var end = found.Count;
        if (AddressInput.ToUrl(text, settings.Current.GetSearchEngine()) is { } url)
        {
            var isAddress = AddressInput.ToAddress(text) is not null;
            var typed = new CommandItem(CommandKind.Search, isAddress ? $"Open {text.Trim()}" : $"Search for {text.Trim()}", isAddress ? "" : settings.Current.GetSearchEngine().Name, () => open(url));
            // Who types an address wants to go there
            found.Insert(isAddress ? 0 : found.Count, typed);
            if (isAddress) end++;
        }
        // At once, so Enter never runs something that belongs to an earlier text
        Show(found);
        // Private windows show nothing of the history, as everywhere else
        if (isPrivate) return;
        var visited = await library.SearchHistoryAsync(words[0], Candidates);
        // The user went on typing, or closed the box
        if (mine != asked) return;
        var bookmarked = library.Bookmarks;
        var pagesBefore = Best(visited.Where(entry => bookmarked.Find(entry.Url) is null).OrderByDescending(entry => entry.Visits)
            .Select(entry => ToPage(CommandKind.History, entry.Url, entry.Name))).ToList();
        // The selected line stays selected, because the lines are the same objects
        if (pagesBefore.Count > 0) Items = [.. found.Take(end), .. pagesBefore, .. found.Skip(end)];

        IEnumerable<CommandItem> Best(IEnumerable<CommandItem> items) => items.Select(item => (Item: item, Score: item.Score(words)))
            .Where(pair => pair.Score > 0).OrderByDescending(pair => pair.Score).Take(MaxOfKind).Select(pair => pair.Item);
    }

    private CommandItem ToPage(CommandKind kind, string url, string name) => new(kind, name, AddressInput.ToDisplay(url), () => open(url));

    private void Show(IReadOnlyList<CommandItem> items)
    {
        Items = items;
        Select(0);
    }

    private void Select(int index)
    {
        for (var i = 0; i < Items.Count; i++) Items[i].IsSelected = i == index;
    }
}
