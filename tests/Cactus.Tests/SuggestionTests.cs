using System.Text;
using Cactus.Core;
using Cactus.Core.Library;
using Cactus.Core.Storage;
using Cactus.Desktop.ViewModels;

namespace Cactus.Tests;

public sealed class SuggestionTests : IAsyncDisposable
{
    private readonly string folder = Directory.CreateTempSubdirectory("cactus-suggest-").FullName;
    private readonly FakeWeb web = new();
    private readonly List<string> opened = [];
    private readonly SettingsService settings;
    private readonly List<LibraryService> libraries = [];
    private string shown = "";

    public SuggestionTests() => settings = new SettingsService(new SettingsStore(Path.Combine(folder, "s.json")), new AppSettings());

    public async ValueTask DisposeAsync()
    {
        // Both write in the background, and an open file stops the clean-up
        await settings.FlushAsync();
        await Task.WhenAll(libraries.Select(library => library.FlushAsync()));
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        Directory.Delete(folder, true);
    }

    private async Task<SuggestionsViewModel> MakeAsync(bool isPrivate = false)
    {
        var library = await LibraryService.LoadAsync(BrowserDatabase.Open(Path.Combine(folder, "b.db")));
        libraries.Add(library);
        library.SetBookmarks(BookmarkState.Empty.Put(new Bookmark("https://cactus.example/care", "Cactus care", 1)));
        library.AddVisit("https://visited.example/cactus", "Visited", 1);
        library.AddVisit("https://cactus.example/care", "Cactus care", 2);
        web.Answers["https://duckduckgo.com/ac/?type=list&q=cact"] = Encoding.UTF8.GetBytes("""["cact",["cactus","cactus flower"]]""");
        return new SuggestionsViewModel(library, settings, new SearchSuggestions(web), isPrivate, text => shown = text, opened.Add);
    }

    [Fact]
    public async Task PagesComeFirstAndThenSearches()
    {
        var list = await MakeAsync();
        await list.TypeAsync("cact");
        Assert.Equal(["cactus.example/care", "visited.example/cactus", "cactus", "cactus flower"], list.Items.Select(item => item.Text));
        Assert.Equal("Cactus care, cactus.example/care", list.Items[0].ToString());
        list.OpenCommand.Execute(list.Items[2]);
        Assert.Equal(["https://duckduckgo.com/?q=cactus"], opened);
    }

    [Fact]
    public async Task PrivateWindowsTellTheSearchEngineNothing()
    {
        var list = await MakeAsync(isPrivate: true);
        await list.TypeAsync("cact");
        Assert.Equal(["cactus.example/care"], list.Items.Select(item => item.Text));
        Assert.Empty(web.Asked);
    }

    [Fact]
    public async Task SuggestionsOfTheSearchEngineCanBeOff()
    {
        settings.Update(current => current with { SuggestSearches = false });
        var list = await MakeAsync();
        await list.TypeAsync("cact");
        Assert.Equal(2, list.Items.Length);
        Assert.Empty(web.Asked);
    }

    [Fact]
    public async Task QuickTypingAsksOnce()
    {
        var list = await MakeAsync();
        await Task.WhenAll(list.TypeAsync("c"), list.TypeAsync("ca"), list.TypeAsync("cact"));
        Assert.Single(web.Asked);
    }

    [Fact]
    public async Task ClosingStopsWhatWasAsked()
    {
        var list = await MakeAsync();
        var typing = list.TypeAsync("cact");
        list.Close();
        await typing;
        Assert.False(list.IsOpen);
        Assert.Empty(web.Asked);
    }

    [Fact]
    public async Task TheArrowsGoThroughTheListAndBack()
    {
        var list = await MakeAsync();
        Assert.False(list.Move(1));
        await list.TypeAsync("cact");
        list.Move(1);
        Assert.Equal("cactus.example/care", shown);
        list.Move(-1);
        Assert.Equal("cact", shown);
        list.Move(-1);
        Assert.Equal("cactus flower", shown);
        Assert.Equal("cactus flower", list.Selected?.Text);
        Assert.True(list.Cancel());
        Assert.Equal("cact", shown);
        Assert.False(list.IsOpen);
    }

    [Theory]
    [InlineData("cactus care", true)]
    [InlineData("wetter münchen", true)]
    [InlineData("example.com", false)]
    [InlineData("example.com/secret?token=1", false)]
    [InlineData("https://example.com", false)]
    [InlineData("file://server/x", false)]
    [InlineData("192.168.1.1", false)]
    [InlineData("", false)]
    public void AddressesAreNotSent(string text, bool isSearch) => Assert.Equal(isSearch, SearchSuggestions.IsSearch(text));

    [Fact]
    public void StrangeAnswersGiveNothing()
    {
        foreach (var answer in new[] { "", "<html>", "[]", "{}", "[\"a\"]", "[\"a\",{}]", "[\"a\",[1,null,\"\"]]" }) Assert.Empty(SearchSuggestions.Parse(answer));
        Assert.Equal(["b"], SearchSuggestions.Parse("""["a",["b"," b "],[],{"x":1}]"""));
    }
}
