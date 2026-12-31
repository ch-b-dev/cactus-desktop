using Cactus.AdBlock;
using Cactus.Browser;
using Cactus.Core;
using Cactus.Core.Library;
using Cactus.Core.Updates;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Cactus.Desktop.ViewModels;

/// <summary>A message above the page. <paramref name="Action"/> is null when there is nothing to do.</summary>
public sealed record Notice(string Text, string? ActionLabel = null, Action? Action = null);

/// <summary>A page of the app itself, which covers the web page.</summary>
public enum AppPanel
{
    None,
    Settings,
    Bookmarks,
    History,
    Downloads
}

public sealed partial class BrowserViewModel : ObservableObject, IDisposable
{
    private readonly CurrentPage page;
    private readonly SettingsService settings;
    private readonly LibraryService library;
    private readonly AdBlocker blocker;
    private readonly ISiteData siteData;
    private readonly Func<string, bool> openInSystemBrowser;
    private readonly UpdateService updates;
    private bool editing;
    private bool quiet;
    private bool userWantsFullScreen;
    private string shownUrl = "";

    /// <param name="openInNewTab">Opens an address in the background.</param>
    /// <param name="clearEngineHistory">Clears what the engine remembers about visited pages since that time.</param>
    /// <param name="reviewDownloads">Opens the warning of the engine about files that it holds back.</param>
    public BrowserViewModel(
        CurrentPage page, SettingsService settings, LibraryService library, DownloadService downloads, AdBlocker blocker, ISiteData siteData, SearchSuggestions suggestions,
        UpdateService updates, SiteIcons icons, bool isPrivate, Action<string> openInNewTab, Func<DateTime, Task> clearEngineHistory, Action reviewDownloads, Func<string, bool> openInSystemBrowser)
    {
        this.library = library;
        this.blocker = blocker;
        this.siteData = siteData;
        IsPrivate = isPrivate;
        Bookmarks = new BookmarksViewModel(library, OpenFromList, notice => Notice = notice, icons);
        Shortcuts = new ShortcutsViewModel(settings, icons, OpenFromList, notice => Notice = notice);
        History = new HistoryViewModel(library, OpenFromList, clearEngineHistory);
        Downloads = new DownloadsViewModel(downloads, isPrivate, Open, Review, notice => Notice = notice);
        library.BookmarksChanged += OnBookmarksChanged;
        this.page = page;
        this.settings = settings;
        this.openInSystemBrowser = openInSystemBrowser;
        Settings = new SettingsViewModel(settings, blocker, new SecurityViewModel(settings, siteData, isPrivate, page.Reload), updates);
        settings.Changed += OnSettingsChanged;
        this.updates = updates;
        updates.Changed += OnUpdateChanged;
        AddressSuggestions = new SuggestionsViewModel(library, settings, suggestions, isPrivate, text => SetQuietly(() => Address = text), OpenSuggestion);
        StartSuggestions = new SuggestionsViewModel(library, settings, suggestions, isPrivate, text => SetQuietly(() => StartText = text), OpenSuggestion);
        page.Changed += (_, _) => Update();
        page.Failed += (_, problem) => ShowProblem(problem);
        page.Switched += (_, _) => OnSwitched();
        page.InsecureFound += (_, _) => ShowInsecure();
        page.PopupBlocked += (_, url) => ShowBlockedPopup(url, openInNewTab);
        // The start page doesn't have to wait for the engine
        OnSwitched();

        // The warning belongs to the page, so nothing may cover it
        void Review()
        {
            Panel = AppPanel.None;
            reviewDownloads();
        }

        void OpenFromList(string url, bool inNewTab)
        {
            if (inNewTab) openInNewTab(url);
            else Open(url);
        }
    }

    public bool IsPrivate { get; }

    /// <summary>Private windows keep their own look, and don't show which sites the user likes.</summary>
    public bool HasShortcuts => !IsPrivate;

    /// <summary>Private windows don't show which sites the user likes.</summary>
    public bool IsBookmarksBarShown => !IsPrivate && !IsFullScreen && settings.Current.ShowBookmarksBar;

    public string BookmarksBarText => settings.Current.ShowBookmarksBar ? "Hide bookmarks bar" : "Show bookmarks bar";

    public string VerticalTabsText => settings.Current.VerticalTabs ? "Tabs at the top" : "Tabs on the left";

    public Wallpaper Wallpaper => IsPrivate ? Wallpaper.None : settings.Current.GetWallpaper();

    public bool IsDark => settings.Current.DarkTheme;

    public SettingsViewModel Settings { get; }
    public BookmarksViewModel Bookmarks { get; }
    public ShortcutsViewModel Shortcuts { get; }
    public HistoryViewModel History { get; }
    public DownloadsViewModel Downloads { get; }
    public SuggestionsViewModel AddressSuggestions { get; }
    public SuggestionsViewModel StartSuggestions { get; }

    [ObservableProperty]
    public partial string Address { get; set; } = "";

    /// <summary>The text in the search box of the start page.</summary>
    [ObservableProperty]
    public partial string StartText { get; set; } = "";

    [ObservableProperty]
    public partial string Title { get; private set; } = "Cactus";

    [ObservableProperty]
    public partial bool IsLoading { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ConnectionText))]
    public partial PageSecurity Security { get; private set; }

    [ObservableProperty]
    public partial Notice? Notice { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsStartPageShown), nameof(IsWebPageShown), nameof(ArePagesShown))]
    public partial bool IsStartPage { get; private set; }

    /// <summary>Two tabs are shown next to each other.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ArePagesShown), nameof(SplitText))]
    public partial bool IsSplit { get; set; }

    public string SplitText => IsSplit ? "Close split view" : "Split view";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsStartPageShown), nameof(IsWebPageShown), nameof(ArePagesShown), nameof(IsPanelOpen), nameof(CanBookmark), nameof(HasArticle))]
    public partial AppPanel Panel { get; private set; }

    public bool IsPanelOpen => Panel != AppPanel.None;

    [ObservableProperty]
    public partial bool IsBookmarked { get; private set; }

    public bool CanBookmark => !IsPanelOpen && AddressInput.IsWebUrl(page.Url);

    public bool IsStartPageShown => IsStartPage && !IsPanelOpen;

    public bool IsWebPageShown => !IsStartPage && !IsPanelOpen;

    /// <summary>The page next to the start page has to stay on the screen.</summary>
    public bool ArePagesShown => !IsPanelOpen && (!IsStartPage || IsSplit) && !IsSnipping;

    /// <summary>A picture of the page is in its place, and the user marks a part of it.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ArePagesShown))]
    public partial bool IsSnipping { get; set; }

    /// <summary>What the site asks for, or null.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(QuestionText))]
    public partial PermissionQuestion? Question { get; private set; }

    public string QuestionText => Question is { } question
        ? $"{HostOf(question.Origin)} wants to {SitePermissionText.Request(question.Permission)}."
        : "";

    public string ConnectionText => Security switch
    {
        PageSecurity.Secure => "The connection is encrypted, and the certificate of the site is valid.",
        PageSecurity.NotSecure => "The connection isn't encrypted. Others on the network can read and change what you see and send.",
        _ => "This page didn't come from a website."
    };

    /// <summary>The decisions for the site of this page. They are loaded when its menu opens.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<PermissionRow> SitePermissions { get; private set; } = [];

    /// <summary>The page has an article for the reader.</summary>
    public bool HasArticle => CanBookmark && page.HasArticle;

    /// <summary>The shield is only there when there is something to choose for this site.</summary>
    public bool IsShieldShown => CanBookmark && blocker.IsEnabled;

    public bool IsBlockingHere => blocker.IsActiveOn(page.Url, IsPrivate);

    /// <summary>The site that a choice in the shield is for.</summary>
    public string Site => AdBlocker.SiteOf(page.Url);

    public string BlockedText => !IsBlockingHere ? "Ads and trackers are allowed here" : page.BlockedCount switch
    {
        0 => "No ads or trackers blocked on this page",
        1 => "1 ad or tracker blocked on this page",
        var count => $"{count} ads and trackers blocked on this page"
    };

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsZoomed))]
    public partial int ZoomPercent { get; private set; } = 100;

    public bool IsZoomed => ZoomPercent != 100;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsBookmarksBarShown))]
    public partial bool IsFullScreen { get; private set; }

    /// <summary>The window is too narrow for all buttons, so some of them move into the menu.</summary>
    [ObservableProperty]
    public partial bool IsCompact { get; set; }

    public void Dispose()
    {
        settings.Changed -= OnSettingsChanged;
        updates.Changed -= OnUpdateChanged;
        CloseSuggestions();
        Settings.Dispose();
        library.BookmarksChanged -= OnBookmarksChanged;
        Bookmarks.Dispose();
        Shortcuts.Dispose();
        History.Dispose();
        Downloads.Dispose();
    }

    /// <summary>Bookmarks the page and returns the editor for it, or null when the page can't have a bookmark.</summary>
    public BookmarkEditorViewModel? EditBookmark() => CanBookmark ? Bookmarks.EditPage(page.Url, page.Title) : null;

    /// <summary>The whole address, ready to copy. While the user types, the page must not change the text.</summary>
    public void StartEditing()
    {
        editing = true;
        SetQuietly(() => Address = IsStartPage ? "" : page.Url);
    }

    /// <summary>Shows the address of the page again.</summary>
    public void StopEditing()
    {
        editing = false;
        AddressSuggestions.Close();
        ShowAddress();
    }

    /// <summary>The lists don't follow the window when it moves.</summary>
    public void CloseSuggestions()
    {
        AddressSuggestions.Close();
        StartSuggestions.Close();
    }

    public void ShowNotice(string text) => Notice = new Notice(text);

    public void ShowNotice(string text, string actionLabel, Action action) => Notice = new Notice(text, actionLabel, action);

    [RelayCommand]
    private void Go() => OpenTyped(Address, AddressSuggestions);

    [RelayCommand]
    private void GoFromStartPage() => OpenTyped(StartText, StartSuggestions);

    [RelayCommand(CanExecute = nameof(CanGoBack))]
    private void Back()
    {
        Panel = AppPanel.None;
        page.GoBack();
    }

    [RelayCommand(CanExecute = nameof(CanGoForward))]
    private void Forward()
    {
        Panel = AppPanel.None;
        page.GoForward();
    }

    [RelayCommand]
    private void ReloadOrStop()
    {
        if (page.IsLoading) page.Stop();
        else page.Reload();
    }

    [RelayCommand]
    private void Home() => Open(StartPage.Url);

    [RelayCommand]
    private void OpenPanel(AppPanel panel)
    {
        // Nothing from private windows is in the history, so it isn't shown there
        if (panel != AppPanel.History || !IsPrivate) Panel = panel;
    }

    [RelayCommand]
    private void ClosePanel() => Panel = AppPanel.None;

    [RelayCommand]
    private void ToggleBookmarksBar()
    {
        // Nobody would see the change there
        if (!IsPrivate && !IsFullScreen) settings.Update(current => current with { ShowBookmarksBar = !current.ShowBookmarksBar });
    }

    [RelayCommand]
    private void ToggleVerticalTabs() => settings.Update(current => current with { VerticalTabs = !current.VerticalTabs });

    /// <summary>Puts this page on the start page.</summary>
    [RelayCommand]
    private void AddShortcut()
    {
        if (CanBookmark) Shortcuts.AddPage(page.Url, page.Title);
    }

    [RelayCommand]
    private void ZoomIn() => page.Zoom = ZoomLevels.Next(page.Zoom);

    [RelayCommand]
    private void ZoomOut() => page.Zoom = ZoomLevels.Previous(page.Zoom);

    [RelayCommand]
    private void ResetZoom() => page.Zoom = 1;

    [RelayCommand]
    private void AllowQuestion() => page.Question?.Answer(true);

    [RelayCommand]
    private void BlockQuestion() => page.Question?.Answer(false);

    /// <summary>The site can ask again later.</summary>
    [RelayCommand]
    private void DismissQuestion() => page.Question?.Answer(null);

    public async Task LoadSitePermissionsAsync()
    {
        SitePermissions = [];
        var host = HostOf(page.Url);
        await SecurityViewModel.TryAsync(async () => SitePermissions =
            [.. (await siteData.GetPermissionsAsync()).Select(saved => new PermissionRow(saved)).Where(row => row.Site == host)]);
    }

    [RelayCommand]
    private async Task ForgetSitePermissionAsync(PermissionRow row)
    {
        await SecurityViewModel.TryAsync(() => siteData.ForgetPermissionAsync(row.Saved));
        await LoadSitePermissionsAsync();
    }

    [RelayCommand]
    private async Task ClearSiteAsync()
    {
        var site = AdBlocker.OwnerOf(page.Url);
        if (!await SecurityViewModel.TryAsync(() => siteData.ClearSiteAsync(page.Url)))
        {
            Notice = new Notice("Cactus couldn't delete the data of this site.");
            return;
        }
        page.Reload();
        Notice = new Notice($"Deleted the cookies and data of {site}.");
    }

    /// <summary>Allows or blocks the ads of this site, and loads the page again to show it.</summary>
    [RelayCommand]
    private void ToggleBlockingHere()
    {
        var site = Site;
        var block = !IsBlockingHere;
        if (IsPrivate)
        {
            blocker.ChooseInPrivate(page.Url, block);
        }
        else
        {
            settings.Update(current => current with
            {
                AllowedSites = block
                    ? [.. current.AllowedSites.Where(allowed => !AdBlocker.Covers(allowed, site))]
                    : [.. current.AllowedSites, site]
            });
        }
        page.Reload();
        UpdateShield();
    }

    [RelayCommand]
    private void ToggleFullScreen()
    {
        userWantsFullScreen = !userWantsFullScreen;
        UpdateFullScreen();
    }

    [RelayCommand]
    private void RunNoticeAction()
    {
        var action = Notice?.Action;
        Notice = null;
        action?.Invoke();
    }

    [RelayCommand]
    private void DismissNotice() => Notice = null;

    private bool CanGoBack() => page.CanGoBack;

    private bool CanGoForward() => page.CanGoForward;

    private void OpenTyped(string text, SuggestionsViewModel suggestions)
    {
        if ((suggestions.Selected?.Url ?? AddressInput.ToUrl(text, settings.Current.GetSearchEngine())) is not { } url) return;
        OpenSuggestion(url);
    }

    private void OpenSuggestion(string url)
    {
        CloseSuggestions();
        editing = false;
        Open(url);
    }

    public bool Open(string url)
    {
        Panel = AppPanel.None;
        if (page.Navigate(url)) return true;
        Notice = new Notice("Cactus can't open this address.");
        return false;
    }

    partial void OnAddressChanged(string value)
    {
        if (editing && !quiet) _ = AddressSuggestions.TypeAsync(value);
    }

    partial void OnStartTextChanged(string value)
    {
        if (!quiet) _ = StartSuggestions.TypeAsync(value);
    }

    /// <summary>Only what the user types asks for suggestions.</summary>
    private void SetQuietly(Action change)
    {
        quiet = true;
        change();
        quiet = false;
    }

    private void OnUpdateChanged(object? sender, EventArgs e)
    {
        // The settings show everything themselves. Elsewhere, only what the user has to know or decide.
        if (Panel == AppPanel.Settings) return;
        switch (updates.State.Status)
        {
            case UpdateStatus.Available when Notice is null:
                Notice = new Notice(UpdatesViewModel.TextOf(updates.State)!, "Update", () => _ = updates.InstallAsync());
                break;
            case UpdateStatus.InstallFailed:
                Notice = new Notice(UpdatesViewModel.TextOf(updates.State)!);
                break;
        }
    }

    partial void OnPanelChanged(AppPanel value)
    {
        History.IsShown = value == AppPanel.History;
        if (value == AppPanel.Settings) _ = Settings.Security.ShowAsync();
        UpdateShield();
    }

    private void ShowInsecure()
    {
        if (page.InsecureUrl is not { } url) return;
        Notice = new Notice(
            $"Cactus couldn't open {HostOf(url)} with encryption. Without it, others on the network can read and change what you see and send.",
            "Open anyway", page.OpenInsecure);
    }

    private static string HostOf(string url) => Uri.TryCreate(url, UriKind.Absolute, out var uri) ? uri.Authority : url;

    private void ShowBlockedPopup(string url, Action<string> open)
    {
        Notice = AddressInput.IsWebUrl(url)
            ? new Notice($"Cactus blocked a pop-up window from {AdBlocker.SiteOf(url)}.", "Open", () => open(url))
            : new Notice("Cactus blocked a pop-up window.");
    }

    private void UpdateShield()
    {
        OnPropertyChanged(nameof(IsShieldShown));
        OnPropertyChanged(nameof(IsBlockingHere));
        OnPropertyChanged(nameof(Site));
        OnPropertyChanged(nameof(BlockedText));
    }

    private void OnBookmarksChanged(object? sender, EventArgs e) => UpdateBookmark();

    private void UpdateBookmark()
    {
        IsBookmarked = library.Bookmarks.Find(page.Url) is not null;
        OnPropertyChanged(nameof(CanBookmark));
        OnPropertyChanged(nameof(HasArticle));
    }

    private void OnSwitched()
    {
        editing = false;
        Panel = AppPanel.None;
        shownUrl = page.Url;
        StartText = "";
        Notice = null;
        Update();
        CheckGoogle();
        ShowInsecure();
        if (page.Problem is { } problem) ShowProblem(problem);
    }

    private void ShowProblem(PageProblem problem) => Notice = problem switch
    {
        PageProblem.PageStopped => new Notice("This page stopped working.", "Reload", page.Reload),
        PageProblem.BadCertificate => new Notice(
            "Cactus didn't open the new page, because the certificate of its site isn't valid. Somebody could be trying to read what you send. Try again later, or on another network."),
        _ => new Notice("The browser engine stopped. Close Cactus and open it again.")
    };

    private void Update()
    {
        var url = page.Url;
        IsStartPage = url == StartPage.Url;
        if (url != shownUrl)
        {
            shownUrl = url;
            StartText = "";
            Notice = null;
            CheckGoogle();
        }
        if (!editing) ShowAddress();
        UpdateBookmark();
        UpdateShield();
        var app = IsPrivate ? "Cactus (private)" : "Cactus";
        Title = IsStartPage || string.IsNullOrWhiteSpace(page.Title) ? app : $"{page.Title} - {app}";
        IsLoading = page.IsLoading;
        Question = page.Question;
        Security = PageSecurityCheck.For(url, page.LoadFailed || !page.IsShown);
        ZoomPercent = (int)Math.Round(page.Zoom * 100);
        UpdateFullScreen();
        BackCommand.NotifyCanExecuteChanged();
        ForwardCommand.NotifyCanExecuteChanged();
    }

    private void CheckGoogle()
    {
        if (!GoogleSignIn.IsRefused(page.Url)) return;
        Notice = new Notice(
            "Google doesn't allow sign-in in this browser. You can use Google in your main browser instead.",
            "Open main browser", OpenGoogle);
    }

    private void ShowAddress() => Address = IsStartPage ? "" : AddressInput.ToDisplay(page.Url);

    private void UpdateFullScreen() => IsFullScreen = userWantsFullScreen || page.WantsFullScreen;

    private void OnSettingsChanged(object? sender, EventArgs e)
    {
        Settings.Refresh();
        UpdateShield();
        OnPropertyChanged(nameof(Wallpaper));
        OnPropertyChanged(nameof(IsDark));
        OnPropertyChanged(nameof(IsBookmarksBarShown));
        OnPropertyChanged(nameof(BookmarksBarText));
        OnPropertyChanged(nameof(VerticalTabsText));
    }

    private void OpenGoogle()
    {
        if (!openInSystemBrowser(GoogleSignIn.AccountPage))
            Notice = new Notice("Windows couldn't open your main browser.");
    }
}
