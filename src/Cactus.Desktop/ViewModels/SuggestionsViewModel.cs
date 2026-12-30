using System.Collections.Immutable;
using Cactus.Core;
using Cactus.Core.Library;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Cactus.Desktop.ViewModels;

/// <param name="Text">What the address bar shows while this is selected.</param>
/// <param name="Detail">The title of a page, or empty for a search.</param>
public sealed partial class Suggestion(string text, string detail, string url, bool isSearch) : ObservableObject
{
    public string Text => text;
    public string Detail => detail;
    public string Url => url;
    public bool IsSearch => isSearch;

    [ObservableProperty]
    public partial bool IsSelected { get; set; }

    public override string ToString() => detail.Length > 0 ? $"{detail}, {text}" : text;
}

/// <summary>
/// The list under an address bar: pages from the bookmarks and the history, and then searches from the search engine.
/// </summary>
/// <param name="show">Puts a text into the address bar, without counting as typed.</param>
/// <param name="open">Opens the address of a suggestion.</param>
public sealed partial class SuggestionsViewModel(
    LibraryService library, SettingsService settings, SearchSuggestions engine, bool isPrivate, Action<string> show, Action<string> open) : ObservableObject
{
    private const int MaxPages = 3;
    private const int MaxSearches = 5;
    private const int Candidates = 20;

    /// <summary>So that quick typing doesn't ask the search engine for every letter.</summary>
    private static readonly TimeSpan Pause = TimeSpan.FromMilliseconds(150);

    private CancellationTokenSource? asking;
    private string typed = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsOpen))]
    public partial ImmutableArray<Suggestion> Items { get; private set; } = [];

    public bool IsOpen => Items.Length > 0;

    public Suggestion? Selected => Items.FirstOrDefault(item => item.IsSelected);

    public async Task TypeAsync(string text)
    {
        asking?.Cancel();
        typed = text;
        var words = text.Trim();
        if (words.Length == 0)
        {
            Items = [];
            return;
        }
        var mine = asking = new CancellationTokenSource();
        var pages = await FindPagesAsync(words);
        if (mine.IsCancellationRequested) return;
        // What still fits stays, or the list would jump with every letter
        Items = [.. pages, .. Items.Where(item => item.IsSearch && item.Text.StartsWith(words, StringComparison.CurrentCultureIgnoreCase)).Select(item => ToSearch(item.Text))];
        if (isPrivate || !settings.Current.SuggestSearches) return;
        try
        {
            await Task.Delay(Pause, mine.Token);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        var searches = await engine.GetAsync(settings.Current.GetSearchEngine(), words, mine.Token);
        // Nothing may move while the user chooses
        if (mine.IsCancellationRequested || Selected is not null) return;
        Items = [.. pages, .. searches.Take(MaxSearches).Select(ToSearch)];
    }

    /// <summary>Goes through the list, and past its end back to what was typed. False if there is no list.</summary>
    public bool Move(int step)
    {
        if (!IsOpen) return false;
        var places = Items.Length + 1;
        var old = Selected is { } selected ? Items.IndexOf(selected) + 1 : 0;
        var place = (old + step + places) % places;
        for (var i = 0; i < Items.Length; i++) Items[i].IsSelected = i == place - 1;
        show(place == 0 ? typed : Items[place - 1].Text);
        return true;
    }

    /// <summary>Closes the list and brings back what was typed. False if there is no list.</summary>
    public bool Cancel()
    {
        if (!IsOpen) return false;
        Close();
        show(typed);
        return true;
    }

    public void Close()
    {
        asking?.Cancel();
        Items = [];
    }

    [RelayCommand]
    private void Open(Suggestion suggestion) => open(suggestion.Url);

    private Suggestion ToSearch(string text) => new(text, "", settings.Current.GetSearchEngine().SearchUrl(text), isSearch: true);

    private async Task<IReadOnlyList<Suggestion>> FindPagesAsync(string words)
    {
        var pages = library.Bookmarks.Search(words).Take(MaxPages).Select(bookmark => (bookmark.Url, bookmark.Name)).ToList();
        // Private windows show nothing of the history, as everywhere else
        if (!isPrivate)
            pages.AddRange((await library.SearchHistoryAsync(words, Candidates)).OrderByDescending(entry => entry.Visits).Select(entry => (entry.Url, entry.Name)));
        return [.. pages.DistinctBy(page => page.Url).Take(MaxPages).Select(page => new Suggestion(AddressInput.ToDisplay(page.Url), page.Name, page.Url, isSearch: false))];
    }
}
