using System.Net.Http;
using Cactus.AdBlock;
using Cactus.Browser;
using Cactus.Core;
using Cactus.Core.Library;
using Cactus.Desktop;
using Cactus.Desktop.ViewModels;

namespace Cactus.Tests;

public sealed class BrowserViewModelTests : IDisposable
{
    private readonly FakePage page = new();
    private readonly CurrentPage current = new();
    private readonly List<string> opened = [];
    private readonly List<string> inNewTab = [];
    private readonly string settingsFile = Path.Combine(Path.GetTempPath(), $"cactus-test-{Guid.NewGuid():N}.json");
    private readonly SettingsService settings;
    private readonly FakeSiteData siteData = new();
    private readonly AdBlocker blocker = new(new FilterStore(Path.Combine(Path.GetTempPath(), "cactus-no-lists"), new HttpClient()));
    private readonly FakeWeb web = new();
    private readonly Cactus.Core.Updates.UpdateService updates = FakeWeb.NoUpdates();
    private readonly BrowserViewModel viewModel;

    public BrowserViewModelTests()
    {
        var library = LibraryService.LoadAsync(null).GetAwaiter().GetResult();
        settings = new SettingsService(new SettingsStore(settingsFile), new AppSettings());
        settings.Changed += (_, _) => ApplyBlocking();
        ApplyBlocking();
        current.SwitchTo(page);
        viewModel = new BrowserViewModel(current, settings, library, new DownloadService(library), blocker, siteData, new SearchSuggestions(web), updates, new SiteIcons(), isPrivate: false, inNewTab.Add, _ => Task.CompletedTask, () => { }, url =>
        {
            opened.Add(url);
            return true;
        });
    }

    public void Dispose()
    {
        blocker.Dispose();
        File.Delete(settingsFile);
    }

    private void ApplyBlocking() => blocker.Apply(new BlockSettings(settings.Current.BlockAds, settings.Current.AllowedSites, [], ""));

    [Fact]
    public void TheShieldAllowsAndBlocksASite()
    {
        page.BlockedCount = 3;
        page.Show("https://www.news.com/story");
        Assert.True(viewModel.IsShieldShown && viewModel.IsBlockingHere);
        Assert.StartsWith("3 ads", viewModel.BlockedText);
        viewModel.ToggleBlockingHereCommand.Execute(null);
        Assert.Equal(["news.com"], settings.Current.AllowedSites);
        Assert.False(viewModel.IsBlockingHere);
        Assert.Equal(1, page.Reloads);
        page.Show("https://m.news.com/");
        viewModel.ToggleBlockingHereCommand.Execute(null);
        Assert.Empty(settings.Current.AllowedSites);
        Assert.True(viewModel.IsBlockingHere);
        settings.Update(current => current with { BlockAds = false });
        Assert.False(viewModel.IsShieldShown);
    }

    [Fact]
    public async Task AChoiceInAPrivateWindowIsNotSaved()
    {
        page.Show("https://www.news.com/story");
        var library = await LibraryService.LoadAsync(null);
        using var hidden = new BrowserViewModel(
            current, settings, library, new DownloadService(library), blocker, siteData, new SearchSuggestions(web), updates, new SiteIcons(), isPrivate: true, _ => { }, _ => Task.CompletedTask, () => { }, _ => true);
        // The start page of private windows doesn't show what the user likes
        Assert.False(hidden.HasShortcuts);
        Assert.False(hidden.IsBookmarksBarShown);
        hidden.ToggleBookmarksBarCommand.Execute(null);
        Assert.True(viewModel.IsBookmarksBarShown);
        Assert.Equal(Wallpaper.None, hidden.Wallpaper);
        Assert.Equal(Wallpaper.Dunes, viewModel.Wallpaper);
        hidden.ToggleBlockingHereCommand.Execute(null);
        Assert.False(hidden.IsBlockingHere);
        Assert.True(viewModel.IsBlockingHere);
        Assert.Empty(settings.Current.AllowedSites);
    }

    [Fact]
    public void TheBookmarksBarCanBeHidden()
    {
        Assert.True(viewModel.IsBookmarksBarShown);
        viewModel.ToggleBookmarksBarCommand.Execute(null);
        Assert.False(viewModel.IsBookmarksBarShown || viewModel.Settings.ShowBookmarksBar);
        Assert.Equal("Show bookmarks bar", viewModel.BookmarksBarText);
        viewModel.Settings.ShowBookmarksBar = true;
        Assert.True(viewModel.IsBookmarksBarShown);
        viewModel.ToggleFullScreenCommand.Execute(null);
        Assert.False(viewModel.IsBookmarksBarShown);
    }

    [Fact]
    public void TheTabsCanGoToTheLeft()
    {
        Assert.Equal("Tabs on the left", viewModel.VerticalTabsText);
        viewModel.ToggleVerticalTabsCommand.Execute(null);
        Assert.True(settings.Current.VerticalTabs && viewModel.Settings.VerticalTabs);
        Assert.Equal("Tabs at the top", viewModel.VerticalTabsText);
        viewModel.Settings.VerticalTabs = false;
        Assert.False(settings.Current.VerticalTabs);
    }

    [Fact]
    public void ABlockedPopupCanBeOpened()
    {
        page.BlockPopup("https://pop.example/x");
        viewModel.RunNoticeActionCommand.Execute(null);
        Assert.Equal(["https://pop.example/x"], inNewTab);
        page.BlockPopup("about:blank");
        Assert.Null(viewModel.Notice?.ActionLabel);
    }

    [Fact]
    public void GoOpensWhatWasTyped()
    {
        viewModel.Address = "example.com";
        viewModel.GoCommand.Execute(null);
        Assert.Equal("https://example.com", page.Url);
    }

    [Fact]
    public void ThePageDoesNotOverwriteTyping()
    {
        viewModel.StartEditing();
        viewModel.Address = "half an addr";
        page.Show("https://example.com/");
        Assert.Equal("half an addr", viewModel.Address);
        viewModel.StopEditing();
        Assert.Equal("example.com", viewModel.Address);
        viewModel.StartEditing();
        Assert.Equal("https://example.com/", viewModel.Address);
    }

    [Fact]
    public void ARefusedGoogleSignInOffersTheMainBrowser()
    {
        page.Show("https://accounts.google.com/v3/signin/rejected?x=1");
        Assert.NotNull(viewModel.Notice?.ActionLabel);
        viewModel.RunNoticeActionCommand.Execute(null);
        Assert.Equal([GoogleSignIn.AccountPage], opened);
        Assert.Null(viewModel.Notice);
    }

    [Fact]
    public void TheNoticeGoesAwayOnAnotherPage()
    {
        page.Show("https://accounts.google.com/v3/signin/rejected");
        page.Show("https://example.com/");
        Assert.Null(viewModel.Notice);
    }

    [Fact]
    public void ACrashedPageCanBeReloaded()
    {
        page.Fail(PageProblem.PageStopped);
        viewModel.RunNoticeActionCommand.Execute(null);
        Assert.Equal(1, page.Reloads);
    }

    [Fact]
    public void AnAddressTheEngineRefusesIsReported()
    {
        page.Refuses = true;
        viewModel.Address = "http://[1";
        viewModel.GoCommand.Execute(null);
        Assert.NotNull(viewModel.Notice);
    }

    [Fact]
    public async Task TheStartPageShowsBeforeTheEngineIsReady()
    {
        page.Show(StartPage.Url);
        var library = await LibraryService.LoadAsync(null);
        using var later = new BrowserViewModel(
            current, settings, library, new DownloadService(library), blocker, siteData, new SearchSuggestions(web), updates, new SiteIcons(), isPrivate: true, _ => { }, _ => Task.CompletedTask, () => { }, _ => true);
        Assert.True(later.IsStartPageShown);
        later.OpenPanelCommand.Execute(AppPanel.History);
        Assert.False(later.IsPanelOpen);
    }

    [Fact]
    public async Task TypingSuggestsButThePageItselfDoesNot()
    {
        page.Show("https://example.com/page");
        viewModel.StartEditing();
        Assert.Empty(web.Asked);
        web.Answers["https://duckduckgo.com/ac/?type=list&q=cact"] = """["cact",["example.com"]]"""u8.ToArray();
        viewModel.Address = "cact";
        for (var i = 0; i < 100 && !viewModel.AddressSuggestions.IsOpen; i++) await Task.Delay(20, TestContext.Current.CancellationToken);
        viewModel.AddressSuggestions.Move(1);
        Assert.Equal("example.com", viewModel.Address);
        viewModel.GoCommand.Execute(null);
        // A suggested search stays a search, also when it looks like an address
        Assert.Equal("https://duckduckgo.com/?q=example.com", page.Url);
        Assert.False(viewModel.AddressSuggestions.IsOpen);
    }

    [Fact]
    public void ScreenReadersHearTheTitlesOfTabs()
    {
        var tabs = new Cactus.Core.Tabs.TabList(new Cactus.Core.Tabs.IdSource());
        var tab = tabs.Add("https://example.com/");
        tabs.Update(tab.Id, tab.Url, "Cactus care");
        tabs.AddToNewGroup(tab.Id, "Plants", 0);
        Assert.Equal(["Plants, 1 tab", "Cactus care"], new TabsViewModel(tabs).Items.Select(item => item.ToString()));
    }

    [Fact]
    public void TheStartPageHasNoAddress()
    {
        viewModel.HomeCommand.Execute(null);
        Assert.True(viewModel.IsStartPageShown);
        Assert.Equal("", viewModel.Address);
        page.Show("https://example.com/");
        Assert.True(viewModel.IsWebPageShown);
    }

    [Fact]
    public void OpeningAPageClosesTheSettings()
    {
        viewModel.OpenPanelCommand.Execute(AppPanel.Settings);
        Assert.False(viewModel.IsWebPageShown);
        viewModel.Address = "example.com";
        viewModel.GoCommand.Execute(null);
        Assert.True(viewModel.IsWebPageShown);
    }

    [Fact]
    public async Task TheChosenSearchEngineIsUsedAndSaved()
    {
        viewModel.Settings.Engine = SearchEngine.FromId("GOOGLE");
        viewModel.StartText = "cactus";
        viewModel.GoFromStartPageCommand.Execute(null);
        Assert.Equal("https://www.google.com/search?q=cactus", page.Url);
        viewModel.Settings.Engine = null;
        Assert.Equal("GOOGLE", settings.Current.SearchEngineId);
        await settings.FlushAsync();
    }

    [Fact]
    public void AVideoLeavesFullScreenByItself()
    {
        page.SetFullScreen(true);
        Assert.True(viewModel.IsFullScreen);
        page.SetFullScreen(false);
        Assert.False(viewModel.IsFullScreen);
    }

    [Fact]
    public void SwitchingTabsShowsTheOtherPage()
    {
        page.Show("https://example.com/");
        viewModel.StartEditing();
        viewModel.OpenPanelCommand.Execute(AppPanel.Settings);
        var other = new FakePage();
        other.Show("https://other.example/");
        other.Fail(PageProblem.PageStopped);
        current.SwitchTo(other);
        Assert.Equal("other.example", viewModel.Address);
        Assert.True(viewModel.IsWebPageShown);
        Assert.NotNull(viewModel.Notice);
        page.Show("https://hidden.example/");
        Assert.Equal("other.example", viewModel.Address);
        current.SwitchTo(page);
        Assert.Equal("hidden.example", viewModel.Address);
        Assert.Null(viewModel.Notice);
    }

    [Fact]
    public void ABookmarkBelongsToItsPage()
    {
        Assert.Null(viewModel.EditBookmark());
        page.Show("https://example.com/");
        var editor = viewModel.EditBookmark()!;
        Assert.Equal("Bookmark added", editor.Heading);
        editor.Name = "Mine";
        editor.Apply();
        Assert.True(viewModel.IsBookmarked);
        page.Show("https://other.example/");
        Assert.False(viewModel.IsBookmarked);
        page.Show("https://example.com/");
        Assert.Equal("Mine", viewModel.EditBookmark()!.Name);
        viewModel.OpenPanelCommand.Execute(AppPanel.Bookmarks);
        Assert.False(viewModel.CanBookmark);
        viewModel.Bookmarks.Open(viewModel.Bookmarks.Rows[0], inNewTab: true);
        Assert.Equal(["https://example.com/"], inNewTab);
        Assert.True(viewModel.IsPanelOpen);
        page.Show("https://other.example/");
        viewModel.Bookmarks.Open(viewModel.Bookmarks.Rows[0], inNewTab: false);
        Assert.Equal("https://example.com/", page.Url);
        Assert.True(viewModel.IsWebPageShown);
    }

    [Fact]
    public void APageWithoutEncryptionOpensAfterConsent()
    {
        page.Show("https://before.example/");
        page.OfferInsecure("http://old.example/x");
        Assert.Contains("old.example", viewModel.Notice?.Text);
        // The offer is still there after looking at another tab
        current.SwitchTo(new FakePage());
        Assert.Null(viewModel.Notice);
        current.SwitchTo(page);
        viewModel.RunNoticeActionCommand.Execute(null);
        Assert.Equal("http://old.example/x", page.Url);
        Assert.Null(viewModel.Notice);
        Assert.Equal(PageSecurity.NotSecure, viewModel.Security);
    }

    [Fact]
    public void QuestionsNameTheSiteThatAsks()
    {
        bool? answer = null;
        page.Show("https://news.example/");
        page.Ask(new PermissionQuestion("https://maps.example:8443/", SitePermission.Location, value => answer = value));
        Assert.Equal("maps.example:8443 wants to know where you are.", viewModel.QuestionText);
        viewModel.BlockQuestionCommand.Execute(null);
        Assert.False(answer);
        page.Ask(null);
        Assert.Null(viewModel.Question);
    }

    [Fact]
    public async Task TheSiteMenuShowsOnlyItsOwnPermissions()
    {
        siteData.Permissions.Add(new SavedPermission("https://news.example/", SitePermission.Camera, true));
        siteData.Permissions.Add(new SavedPermission("https://other.example/", SitePermission.Camera, false));
        page.Show("https://news.example/a");
        await viewModel.LoadSitePermissionsAsync();
        await viewModel.ForgetSitePermissionCommand.ExecuteAsync(Assert.Single(viewModel.SitePermissions));
        Assert.Empty(viewModel.SitePermissions);
        viewModel.OpenPanelCommand.Execute(AppPanel.Settings);
        Assert.Equal("Blocked", Assert.Single(viewModel.Settings.Security.Permissions).State);
        await viewModel.Settings.Security.ClearGoogleAsync();
        await viewModel.ClearSiteCommand.ExecuteAsync(null);
        Assert.Equal(["google", "https://news.example/a"], siteData.Cleared);
        Assert.Equal(2, page.Reloads);
    }

    private sealed class FakeSiteData : ISiteData
    {
        public List<SavedPermission> Permissions { get; } = [];
        public List<string> Cleared { get; } = [];

        public Task<IReadOnlyList<SavedPermission>> GetPermissionsAsync() => Task.FromResult<IReadOnlyList<SavedPermission>>([.. Permissions]);

        public Task ForgetPermissionAsync(SavedPermission permission)
        {
            Permissions.Remove(permission);
            return Task.CompletedTask;
        }

        public Task ClearSiteAsync(string url) => Clear(url);
        public Task ClearGoogleAsync() => Clear("google");
        public Task ClearAllAsync() => Clear("all");

        private Task Clear(string what)
        {
            Cleared.Add(what);
            return Task.CompletedTask;
        }
    }

    private sealed class FakePage : IBrowserPage
    {
        public string Url { get; private set; } = "";
        public string Title => "";
        public bool IsLoading => false;
        public bool LoadFailed => false;
        public bool IsShown => true;
        public PageProblem? Problem { get; private set; }
        public bool WantsFullScreen { get; private set; }
        public double Zoom { get; set; } = 1;
        public bool CanGoBack => false;
        public bool CanGoForward => false;
        public bool Refuses { get; set; }
        public int Reloads { get; private set; }

        public event EventHandler? Changed;
        public event EventHandler<PageProblem>? Failed;
        public int BlockedCount { get; set; }
        public PermissionQuestion? Question { get; private set; }
        public string? InsecureUrl { get; private set; }
        public event EventHandler? InsecureFound;
        public event EventHandler<string>? PopupBlocked;

        public void Ask(PermissionQuestion? question)
        {
            Question = question;
            Changed?.Invoke(this, EventArgs.Empty);
        }

        public void OfferInsecure(string url)
        {
            InsecureUrl = url;
            InsecureFound?.Invoke(this, EventArgs.Empty);
        }

        public void OpenInsecure()
        {
            var url = InsecureUrl!;
            InsecureUrl = null;
            Show(url);
        }

        public void BlockPopup(string url) => PopupBlocked?.Invoke(this, url);

        public bool Navigate(string url)
        {
            if (!Refuses) Show(url);
            return !Refuses;
        }

        public void Show(string url)
        {
            Url = url;
            Changed?.Invoke(this, EventArgs.Empty);
        }

        public void SetFullScreen(bool value)
        {
            WantsFullScreen = value;
            Changed?.Invoke(this, EventArgs.Empty);
        }

        public void Fail(PageProblem problem)
        {
            Problem = problem;
            Failed?.Invoke(this, problem);
        }

        public void GoBack() { }
        public void GoForward() { }
        public void Reload() => Reloads++;
        public void Stop() { }
    }
}
