using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Shell;
using System.Windows.Threading;
using Cactus.Browser;
using Cactus.Core;
using Cactus.Core.Storage;
using Cactus.Core.Tabs;
using Cactus.Desktop.ViewModels;
using Cactus.Desktop.Views;
using Microsoft.Web.WebView2.Core;
using MouseGesture = Cactus.Core.MouseGesture;

namespace Cactus.Desktop;

public partial class BrowserWindow : Window
{
    private const double CompactWidth = 640;

    private const double TitleHeight = 44;
    private const double TitleHeightWithoutTabs = 36;
    private const double SideWidth = 232;
    private const double NarrowSideWidth = 44;

    // Windows puts this much of a maximized window outside the screen
    private const double MaximizedOverhang = 8;

    private readonly BrowserServices services;
    private readonly long id;
    private readonly bool isPopup;
    private readonly string? appUrl;
    private readonly MouseWatcher mouse;
    private readonly bool isPrivate;
    private readonly TabList tabs;
    private readonly TabHost host;
    private readonly BrowserViewModel viewModel;
    private readonly CommandBoxViewModel commandBox;
    private readonly DispatcherTimer hintTimer = new() { Interval = TimeSpan.FromSeconds(3) };
    private WindowState stateBeforeFullScreen;
    private bool hadGlass;

    /// <param name="saved">The tabs from last time, or null for a new window with the start page.</param>
    /// <param name="popupUrl">A page opened this window for this address. It has no tabs and isn't saved.</param>
    /// <param name="isPrivate">Nothing in this window is saved, and it shares no cookies with normal windows.</param>
    /// <param name="url">What the first tab shows, instead of the start page.</param>
    /// <param name="appUrl">The window is for this site, as if it was a program. It has no tabs and isn't saved.</param>
    public BrowserWindow(BrowserServices services, SavedWindow? saved = null, string? popupUrl = null, bool isPrivate = false, string? url = null, string? appUrl = null)
    {
        InitializeComponent();
        this.services = services;
        this.isPrivate = isPrivate;
        this.appUrl = appUrl;
        isPopup = popupUrl is not null || appUrl is not null;
        id = saved?.Id ?? services.Ids.Next();
        tabs = new TabList(services.Ids, saved?.Tabs);
        if (tabs.State.Tabs.Count == 0) tabs.Add(popupUrl ?? appUrl ?? url ?? StartPage.Url);

        var row = new TabsViewModel(tabs);
        host = new TabHost(Pages, services, tabs, OpenPopupAsync, popupUrl is not null, isPrivate, appUrl is not null);
        host.PrivateWindowRequested += link => new BrowserWindow(services, isPrivate: true, url: link).Show();
        host.PageChanged += (tab, page) => row.UpdatePage(
            tab, page.IsLoading, page.Icon, page.IsMuted ? TabSound.Muted : page.IsPlayingAudio ? TabSound.Playing : TabSound.None);
        row.MuteWanted += host.ToggleMute;
        row.SplitWanted += ToggleSplit;
        viewModel = new BrowserViewModel(
            host.Current, services.Settings, services.Library, services.Downloads, services.Blocker, new SiteData(host.GetStartedPageAsync),
            services.Suggestions, services.Updates, services.Icons, isPrivate,
            OpenInNewTab, ClearEngineHistoryAsync, ReviewDownloads, SystemBrowser.Open);
        viewModel.PropertyChanged += OnViewModelChanged;
        host.SplitChanged += (_, _) => UpdateSplit(row);
        Pages.SidesChanged += () => StartView.Margin = Snip.Margin = Pages.ActivePlace;
        Snip.Done += OnSnipDone;
        host.Current.Switched += (_, _) => EndSnip();
        // First, or the strip would get the data of the window for a moment
        Strip.DataContext = row;
        DataContext = viewModel;
        BookmarksPanel.DataContext = viewModel.Bookmarks;
        BookmarksRow.DataContext = viewModel.Bookmarks;
        HistoryPanel.DataContext = viewModel.History;
        DownloadsPanel.DataContext = viewModel.Downloads;
        BookmarksPanel.EditorNeeded += ShowEditor;
        BookmarksRow.EditorNeeded += ShowEditor;
        BookmarksRow.Opened += FocusContentLater;
        BookmarksRow.HideWanted += () => viewModel.ToggleBookmarksBarCommand.Execute(null);
        BookmarksRow.AllWanted += () => viewModel.OpenPanelCommand.Execute(AppPanel.Bookmarks);
        commandBox = new CommandBoxViewModel(services.Library, services.Settings, isPrivate, CollectCommands, OpenHere);
        Commands.DataContext = commandBox;
        Commands.Left += FocusContentLater;
        Editor.Done += (_, _) => EditorPopup.IsOpen = false;
        Editor.Cancelled += (_, _) =>
        {
            Editor.DataContext = null;
            EditorPopup.IsOpen = false;
        };
        if (isPrivate)
        {
            PrivateBadge.Visibility = Visibility.Visible;
            HistoryItem.Visibility = Visibility.Collapsed;
            AppItem.Visibility = Visibility.Collapsed;
            BookmarksBarItem.Visibility = Visibility.Collapsed;
        }
        UpdatePrivateColors();
        if (isPopup)
        {
            Strip.Visibility = Visibility.Collapsed;
            PopupTitle.Visibility = Visibility.Visible;
            NewTabItem.Visibility = Visibility.Collapsed;
            VerticalTabsItem.Visibility = Visibility.Collapsed;
            SplitItem.Visibility = Visibility.Collapsed;
            AppItem.Visibility = Visibility.Collapsed;
            BookmarksBarItem.Visibility = Visibility.Collapsed;
            // Small windows of a page have no room for it
            BookmarksRow.Visibility = Visibility.Collapsed;
        }
        if (appUrl is not null)
        {
            host.Current.Changed += (_, _) => UpdateAppBar();
            UpdateAppBar();
            ShowAppIcon(appUrl);
        }
        tabs.Changed += OnTabsChanged;
        tabs.Changed += (_, _) => UpdateSplit(row);
        host.Current.Switched += (_, _) => FocusContentLater();
        if (!isPopup && !isPrivate && services.ClosedWindow is { } closed)
        {
            // This window takes the place of the one that was waiting for the next start
            services.Session.Save(closed, null);
            services.ClosedWindow = null;
        }
        SaveTabs();

        var settings = services.Settings;
        Width = Math.Clamp(settings.Current.WindowWidth, MinWidth, Math.Max(MinWidth, SystemParameters.WorkArea.Width));
        Height = Math.Clamp(settings.Current.WindowHeight, MinHeight, Math.Max(MinHeight, SystemParameters.WorkArea.Height));
        if (settings.Current.WindowMaximized && !isPopup) WindowState = WindowState.Maximized;
        PlaceTabs();
        mouse = new MouseWatcher(this, host.IsPage) { IsEnabled = settings.Current.MouseGestures };
        mouse.Changed += ShowGesture;
        host.TakesMenu = RunGesture;
        UseOwnTitleBar();

        settings.Changed += OnSettingsChanged;
        settings.SaveFailed += OnSaveFailed;
        services.Session.Failed += OnSessionFailed;
        services.Library.Failed += OnLibraryFailed;
        StateChanged += (_, _) => UpdateMargin();
        SizeChanged += (_, e) => viewModel.IsCompact = e.NewSize.Width < CompactWidth;
        hintTimer.Tick += (_, _) => HideFullScreenHint();
        Deactivated += (_, _) => HideFullScreenHint();
        // Popups stay where they are when the window goes elsewhere
        Deactivated += (_, _) => ClosePopups();
        LocationChanged += (_, _) => ClosePopups();
        SizeChanged += (_, _) => ClosePopups();
        UpdateMargin();
    }

    private bool IsInFullScreen => WindowStyle == WindowStyle.None;

    /// <summary>Links from other programs can open here.</summary>
    public bool TakesLinks => !isPopup && !isPrivate;

    /// <summary>To find the window that the user had last.</summary>
    public long LastUsed { get; private set; }

    public bool IsPrivate => isPrivate;

    public bool HasActiveDownloads => host.HasActiveDownloads;

    public void OpenLink(string url)
    {
        if (WindowState == WindowState.Minimized) SystemCommands.RestoreWindow(this);
        viewModel.ClosePanelCommand.Execute(null);
        tabs.Add(url);
    }

    /// <summary>The page of the selected tab, as soon as it has its engine.</summary>
    public Task<WebViewPage> GetStartedPageAsync() => host.GetStartedPageAsync();

    public void ShowNotice(string text) => viewModel.ShowNotice(text);

    protected override void OnActivated(EventArgs e)
    {
        base.OnActivated(e);
        LastUsed = Environment.TickCount64;
    }

    protected override void OnContentRendered(EventArgs e)
    {
        base.OnContentRendered(e);
        FocusContent();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        if (appUrl is not null) DesktopApps.Mark(new WindowInteropHelper(this).Handle, DesktopApps.IdOf(appUrl, services.Folders));
        UpdateWindowTheme();
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (HandleTabKey(key, Keyboard.Modifiers))
        {
            e.Handled = true;
            return;
        }
        switch (key, Keyboard.Modifiers)
        {
            case (Key.L, ModifierKeys.Control) or (Key.D, ModifierKeys.Alt) when !IsInFullScreen:
                AddressBox.Focus();
                AddressBox.SelectAll();
                break;
            case (Key.N, ModifierKeys.Control):
                new BrowserWindow(services).Show();
                break;
            case (Key.N, ModifierKeys.Control | ModifierKeys.Shift):
                new BrowserWindow(services, isPrivate: true).Show();
                break;
            case (Key.K, ModifierKeys.Control):
                FindAnything();
                break;
            case (Key.S, ModifierKeys.Control | ModifierKeys.Shift):
                StartSnip();
                break;
            case (Key.F8, ModifierKeys.None):
                ToggleFloatingVideo();
                break;
            case (Key.F9, ModifierKeys.None):
                ToggleReader();
                break;
            case (Key.D, ModifierKeys.Control) when !IsInFullScreen:
                EditBookmark();
                break;
            case (Key.Escape, ModifierKeys.None) when viewModel.IsPanelOpen && !AddressBox.IsKeyboardFocused:
                viewModel.ClosePanelCommand.Execute(null);
                break;
            default:
                return;
        }
        e.Handled = true;
    }

    private bool HandleTabKey(Key key, ModifierKeys modifiers)
    {
        switch (key, modifiers)
        {
            case (Key.W or Key.F4, ModifierKeys.Control):
                if (tabs.State.SelectedId is { } selected) tabs.Close(selected);
                return true;
            case var _ when isPopup:
                return false;
            case (Key.E, ModifierKeys.Control | ModifierKeys.Shift):
                if (tabs.State.SelectedId is { } split) ToggleSplit(split);
                return true;
            case (Key.OemComma, ModifierKeys.Control | ModifierKeys.Shift):
                viewModel.ToggleVerticalTabsCommand.Execute(null);
                return true;
            case (Key.T, ModifierKeys.Control):
                tabs.Add(StartPage.Url);
                return true;
            case (Key.M, ModifierKeys.Control):
                if (tabs.State.SelectedId is { } muted) host.ToggleMute(muted);
                return true;
            case (Key.T, ModifierKeys.Control | ModifierKeys.Shift):
                tabs.Reopen();
                return true;
            case (Key.Tab or Key.PageDown, ModifierKeys.Control):
                tabs.SelectNext(1);
                return true;
            case (Key.Tab, ModifierKeys.Control | ModifierKeys.Shift) or (Key.PageUp, ModifierKeys.Control):
                tabs.SelectNext(-1);
                return true;
            case (Key.D9 or Key.NumPad9, ModifierKeys.Control):
                tabs.SelectAt(tabs.State.Tabs.Count - 1);
                return true;
            case (>= Key.D1 and <= Key.D8, ModifierKeys.Control):
                tabs.SelectAt(key - Key.D1);
                return true;
            case (>= Key.NumPad1 and <= Key.NumPad8, ModifierKeys.Control):
                tabs.SelectAt(key - Key.NumPad1);
                return true;
            default:
                return false;
        }
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (e.Cancel) return;
        if (host.HasActiveDownloads && !services.IsEnding && !ConfirmStoppingDownloads())
        {
            e.Cancel = true;
            return;
        }
        if (isPopup || isPrivate) return;
        var others = OtherWindows().ToList();
        // The last window comes back at the next start. Others were closed for good.
        if (services.IsEnding)
        {
            // Everything is saved already
        }
        else if (others.Any(window => !window.isPrivate)) services.Session.Save(id, null);
        else if (others.Count > 0) services.ClosedWindow = id;
        else if (services.Settings.Current.RestoreTabs && tabs.State.Tabs.Count > 0
            && Application.Current.Windows.OfType<BrowserWindow>().Any(window => window.appUrl is not null)) services.Waiting.Add(new SavedWindow(id, tabs.State));
        tabs.Changed -= OnTabsChanged;
        var state = IsInFullScreen ? stateBeforeFullScreen : WindowState;
        var bounds = RestoreBounds;
        services.Settings.Update(current => current with
        {
            WindowMaximized = state == WindowState.Maximized,
            WindowWidth = bounds.IsEmpty ? current.WindowWidth : bounds.Width,
            WindowHeight = bounds.IsEmpty ? current.WindowHeight : bounds.Height
        });
    }

    protected override void OnClosed(EventArgs e)
    {
        base.OnClosed(e);
        hintTimer.Stop();
        mouse.Dispose();
        services.Settings.Changed -= OnSettingsChanged;
        services.Settings.SaveFailed -= OnSaveFailed;
        services.Session.Failed -= OnSessionFailed;
        services.Library.Failed -= OnLibraryFailed;
        viewModel.Dispose();
        // The engine keeps running without this, even when the window is gone
        host.Dispose();
        if (isPrivate && !Application.Current.Windows.OfType<BrowserWindow>().Any(window => window != this && window.isPrivate))
        {
            services.Downloads.ForgetPrivate();
            services.Blocker.ForgetPrivate();
            services.Https.ForgetPrivate();
        }
    }

    private void OpenInNewTab(string url)
    {
        // A window that a page opened has no tabs
        if (isPopup) new BrowserWindow(services, isPrivate: isPrivate, url: url).Show();
        else host.OpenInBackground(url);
    }

    /// <summary>The normal window that the user had last, or null.</summary>
    public static BrowserWindow? FindNormal() =>
        Application.Current.Windows.OfType<BrowserWindow>().Where(window => window.TakesLinks).MaxBy(window => window.LastUsed);

    /// <summary>Opens the windows that waited, and returns one of them. Null when there were none.</summary>
    public static BrowserWindow? OpenWaiting(BrowserServices services)
    {
        var waiting = services.Waiting.ToList();
        services.Waiting.Clear();
        BrowserWindow? last = null;
        foreach (var saved in waiting)
        {
            last = new BrowserWindow(services, saved);
            last.Show();
        }
        return last;
    }

    /// <summary>Shows a site in its own window. It only gets one.</summary>
    public static void OpenApp(BrowserServices services, string url)
    {
        var window = Application.Current.Windows.OfType<BrowserWindow>().FirstOrDefault(window => window.appUrl == url);
        if (window is null)
        {
            window = new BrowserWindow(services, appUrl: url);
            window.Show();
        }
        else if (window.WindowState == WindowState.Minimized)
        {
            SystemCommands.RestoreWindow(window);
        }
        window.Activate();
    }

    /// <summary>Links that leave the window of a site open in a tab of a normal window.</summary>
    private async Task<WebViewPage> OpenInNormalWindowAsync(string url, CoreWebView2WindowFeatures features)
    {
        var window = OpenWaiting(services) ?? FindNormal();
        long? empty = null;
        if (window is null)
        {
            window = new BrowserWindow(services);
            window.Show();
            empty = window.tabs.State.SelectedId;
        }
        if (window.WindowState == WindowState.Minimized) SystemCommands.RestoreWindow(window);
        window.viewModel.ClosePanelCommand.Execute(null);
        var page = await window.host.OpenFromPageAsync(null, url, features);
        if (empty is { } id) window.tabs.Close(id);
        window.Activate();
        return page;
    }

    /// <summary>The site needs no address bar in its own window. Everywhere else, the user has to see where they are.</summary>
    private void UpdateAppBar()
    {
        if (appUrl is null) return;
        var isHome = Uri.TryCreate(host.Current.Url, UriKind.Absolute, out var here) && Uri.TryCreate(appUrl, UriKind.Absolute, out var home)
            && here.Scheme == home.Scheme && here.Port == home.Port && SiteName.KeyOf(here.AbsoluteUri) is { } site && site == SiteName.KeyOf(home.AbsoluteUri)
            && (here.Scheme == Uri.UriSchemeHttps || here.IsLoopback);
        Toolbar.Visibility = viewModel.IsFullScreen || isHome ? Visibility.Collapsed : Visibility.Visible;
    }

    private async void ShowAppIcon(string url)
    {
        if (await services.Icons.FindAsync(url) is { } logo) Icon = logo;
    }

    private void OnMakeApp(object sender, RoutedEventArgs e) => MakeApp();

    private async void MakeApp()
    {
        if (!viewModel.CanBookmark || isPopup || isPrivate) return;
        var (url, title) = (host.Current.Url, host.Current.Title);
        var logo = await services.Icons.FindAsync(url);
        if (StartOptions.ToLink(url) is { } link && DesktopApps.Create(link, title, logo, services.Folders) is { } path)
            viewModel.ShowNotice($"{System.IO.Path.GetFileNameWithoutExtension(path)} is on your desktop now.", "Open", () => OpenApp(services, link));
        else
            viewModel.ShowNotice("Cactus couldn't put this page on the desktop.");
    }

    private Task<WebViewPage> OpenPopupAsync(string url, CoreWebView2WindowFeatures features)
    {
        // Only pop-ups such as sign-in windows ask for a size
        if (appUrl is not null && !features.HasSize) return OpenInNormalWindowAsync(url, features);
        var window = new BrowserWindow(services, popupUrl: url, isPrivate: isPrivate);
        if (features.HasSize)
        {
            window.Width = Math.Clamp(features.Width, MinWidth, Math.Max(MinWidth, SystemParameters.WorkArea.Width));
            window.Height = Math.Clamp(features.Height + TitleBar.Height + Toolbar.Height, MinHeight, Math.Max(MinHeight, SystemParameters.WorkArea.Height));
        }
        window.Show();
        return window.GetStartedPageAsync();
    }

    private void OnTabsChanged(object? sender, EventArgs e)
    {
        SaveTabs();
        if (tabs.State.Tabs.Count > 0) return;
        Close();
        // The user kept the window because of its downloads
        if (host.HasActiveDownloads) tabs.Add(StartPage.Url);
    }

    private IEnumerable<BrowserWindow> OtherWindows() =>
        Application.Current.Windows.OfType<BrowserWindow>().Where(window => window != this && !window.isPopup);

    private bool ConfirmStoppingDownloads() => MessageBox.Show(
        this, "Downloads in this window are still running. Closing it cancels them.\n\nClose the window?", "Cactus",
        MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) == MessageBoxResult.Yes;

    private void SaveTabs()
    {
        if (isPopup || isPrivate) return;
        var keep = services.Settings.Current.RestoreTabs && tabs.State.Tabs.Count > 0;
        services.Session.Save(id, keep ? tabs.State : null);
    }

    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(BrowserViewModel.IsFullScreen):
                UpdateFullScreen();
                break;
            case nameof(BrowserViewModel.IsWebPageShown) or nameof(BrowserViewModel.Panel) when !AddressBox.IsKeyboardFocused:
                FocusContentLater();
                break;
        }
    }

    /// <summary>After the layout, because hidden things can't have the focus.</summary>
    private void FocusContentLater() => Dispatcher.BeginInvoke(FocusContent, DispatcherPriority.Input);

    private void FocusContent()
    {
        switch (viewModel.Panel)
        {
            case AppPanel.Settings:
                SettingsPanel.Focus();
                break;
            case AppPanel.Bookmarks:
                BookmarksPanel.FocusBox();
                break;
            case AppPanel.History:
                HistoryPanel.FocusBox();
                break;
            case AppPanel.Downloads:
                DownloadsPanel.Focus();
                break;
            default:
                if (viewModel.IsStartPage) StartView.FocusBox();
                else host.Focus();
                break;
        }
    }

    private void OnSettingsChanged(object? sender, EventArgs e)
    {
        host.SetDark(services.Settings.Current.DarkTheme);
        host.SetStrictTracking(services.Settings.Current.StrictTracking);
        UpdatePrivateColors();
        UpdateWindowTheme();
        PlaceTabs();
        mouse.IsEnabled = services.Settings.Current.MouseGestures;
        SaveTabs();
    }

    private bool CanRun(MouseGesture gesture) => gesture switch
    {
        MouseGesture.Back => viewModel.BackCommand.CanExecute(null),
        MouseGesture.Forward => viewModel.ForwardCommand.CanExecute(null),
        MouseGesture.PreviousTab or MouseGesture.NextTab => !isPopup && tabs.State.Tabs.Count > 1,
        _ => false
    };

    private void ShowGesture(MouseGesture gesture)
    {
        GestureText.Text = gesture switch
        {
            MouseGesture.Back => "Back",
            MouseGesture.Forward => "Forward",
            MouseGesture.PreviousTab => "Previous tab",
            _ => "Next tab"
        };
        GestureHint.IsOpen = CanRun(gesture);
    }

    /// <summary>A page wants to open its menu. True when the user moved the mouse for a gesture instead.</summary>
    private bool RunGesture()
    {
        var gesture = mouse.Take();
        if (gesture == MouseGesture.None) return false;
        // Later, because the engine waits for the answer
        if (CanRun(gesture)) Dispatcher.BeginInvoke(() =>
        {
            if (!CanRun(gesture)) return;
            switch (gesture)
            {
                case MouseGesture.Back:
                    viewModel.BackCommand.Execute(null);
                    break;
                case MouseGesture.Forward:
                    viewModel.ForwardCommand.Execute(null);
                    break;
                default:
                    tabs.SelectNext(gesture == MouseGesture.NextTab ? 1 : -1);
                    break;
            }
        });
        return true;
    }

    /// <summary>Puts the tabs into the title bar, or into a list on the left.</summary>
    private void PlaceTabs()
    {
        if (isPopup) return;
        var settings = services.Settings.Current;
        SideBar.Width = settings.NarrowTabs ? NarrowSideWidth : SideWidth;
        NarrowButton.ToolTip = settings.NarrowTabs ? "Show the names of the tabs" : "Only show the logos";
        System.Windows.Automation.AutomationProperties.SetName(NarrowButton, (string)NarrowButton.ToolTip);
        if (settings.VerticalTabs == Strip.IsVertical) return;
        var (from, to) = settings.VerticalTabs ? (TopTabs, SideTabs) : (SideTabs, TopTabs);
        from.Children.Remove(Strip);
        Strip.IsVertical = settings.VerticalTabs;
        to.Children.Insert(0, Strip);
        PopupTitle.Visibility = settings.VerticalTabs ? Visibility.Visible : Visibility.Collapsed;
        SideBar.Visibility = settings.VerticalTabs && !IsInFullScreen ? Visibility.Visible : Visibility.Collapsed;
        TitleBar.Height = settings.VerticalTabs ? TitleHeightWithoutTabs : TitleHeight;
        if (IsLoaded && !IsInFullScreen) UseOwnTitleBar();
    }

    private void UpdateSplit(TabsViewModel row)
    {
        row.BesideId = host.BesideId;
        viewModel.IsSplit = host.BesideId is not null;
    }

    /// <summary>Shows a tab next to the selected one, and a new tab next to the selected one itself. The second time ends it.</summary>
    private void ToggleSplit(long id)
    {
        if (tabs.State.SelectedId is not { } selected) return;
        viewModel.ClosePanelCommand.Execute(null);
        if (host.BesideId is { } beside && (id == selected || id == beside)) host.CloseSplit();
        else if (id != selected) host.OpenSplit(selected, id);
        else
        {
            // In this order, the page stays on the screen all the time
            var added = tabs.Add(StartPage.Url, selected, inBackground: true);
            host.OpenSplit(selected, added.Id);
            tabs.Select(added.Id);
        }
    }

    private void OnSplit(object sender, RoutedEventArgs e)
    {
        if (tabs.State.SelectedId is { } selected) ToggleSplit(selected);
    }

    private void OnNarrowTabs(object sender, RoutedEventArgs e) => services.Settings.Update(current => current with { NarrowTabs = !current.NarrowTabs });

    private void OnSaveFailed(object? sender, EventArgs e) => Dispatcher.BeginInvoke(() => ShowNotice("Cactus couldn't save your settings. Check that the disk isn't full."));

    private void OnSessionFailed(object? sender, EventArgs e) =>
        Dispatcher.BeginInvoke(() => ShowNotice("Cactus couldn't save your open tabs. Check that the disk isn't full."));

    private void OnLibraryFailed(object? sender, EventArgs e) =>
        Dispatcher.BeginInvoke(() => ShowNotice("Cactus couldn't save your bookmarks or history. Check that the disk isn't full."));

    private async Task ClearEngineHistoryAsync(DateTime since) => await (await host.GetStartedPageAsync()).ClearHistoryAsync(since);

    private async void ReviewDownloads() => (await host.GetStartedPageAsync()).ReviewDownloads();

    private void UpdatePrivateColors()
    {
        if (!isPrivate) return;
        var colors = new ResourceDictionary();
        ThemeManager.ApplyPrivate(colors, services.Settings.Current.DarkTheme);
        // A menu is a window of its own, which only knows the colors of the app
        foreach (var resources in new[] { Resources, MenuButton.ContextMenu!.Resources })
        {
            resources.MergedDictionaries.Clear();
            resources.MergedDictionaries.Add(colors);
        }
    }

    private void ClosePopups()
    {
        viewModel.CloseSuggestions();
        commandBox.Close();
    }

    private void OpenHere(string url)
    {
        viewModel.Open(url);
        FocusContentLater();
    }

    private void OnFindAnything(object sender, RoutedEventArgs e) =>
        // Later, because the closing menu takes the keyboard back
        Dispatcher.BeginInvoke(commandBox.Open, DispatcherPriority.Background);

    private void FindAnything()
    {
        if (commandBox.IsOpen)
        {
            commandBox.Close();
            FocusContentLater();
        }
        else
        {
            commandBox.Open();
        }
    }

    /// <summary>The open tabs, the current one last, and everything that the menus and keys can do.</summary>
    private IReadOnlyList<CommandItem> CollectCommands()
    {
        var items = new List<CommandItem>();
        if (!isPopup)
        {
            foreach (var tab in tabs.State.Tabs.OrderBy(tab => tab.Id == tabs.State.SelectedId))
            {
                var isStart = tab.Url == StartPage.Url;
                var address = isStart ? "" : AddressInput.ToDisplay(tab.Url);
                items.Add(new CommandItem(CommandKind.Tab, isStart ? "New tab" : string.IsNullOrWhiteSpace(tab.Title) ? address : tab.Title, address, () =>
                {
                    viewModel.ClosePanelCommand.Execute(null);
                    tabs.Select(tab.Id);
                    FocusContentLater();
                }));
            }
            Add("New tab", "Ctrl+T", () => tabs.Add(StartPage.Url));
        }
        void Add(string name, string keys, Action run, string words = "") => items.Add(new CommandItem(CommandKind.Command, name, keys, run, words));
        void AddFor(string name, string keys, System.Windows.Input.ICommand command, object? parameter = null, string words = "")
        {
            if (command.CanExecute(parameter)) Add(name, keys, () => command.Execute(parameter), words);
        }

        AddFor("Settings", "Ctrl+,", viewModel.OpenPanelCommand, AppPanel.Settings, "options preferences theme color search engine blocking privacy security update");
        AddFor("Downloads", "Ctrl+J", viewModel.OpenPanelCommand, AppPanel.Downloads, "files");
        if (!isPrivate) AddFor("History", "Ctrl+H", viewModel.OpenPanelCommand, AppPanel.History, "visited clear delete");
        AddFor("Bookmarks", "Ctrl+Shift+O", viewModel.OpenPanelCommand, AppPanel.Bookmarks, "favorites");
        Add("New window", "Ctrl+N", () => new BrowserWindow(services).Show());
        Add("New private window", "Ctrl+Shift+N", () => new BrowserWindow(services, isPrivate: true).Show(), "incognito");
        if (!isPopup && tabs.CanReopen) Add("Reopen closed tab", "Ctrl+Shift+T", () => tabs.Reopen());
        if (tabs.State.SelectedId is { } selected)
        {
            Add(host.IsMuted(selected) ? "Unmute tab" : "Mute tab", "Ctrl+M", () => host.ToggleMute(selected), "sound audio volume speaker");
            if (!isPopup) Add(viewModel.SplitText, "Ctrl+Shift+E", () => ToggleSplit(selected), "two pages side by side next to each other");
            if (!isPopup && tabs.State.Tabs.Count > 1) Add("Close other tabs", "", () => tabs.CloseOthers(selected));
            Add("Close tab", "Ctrl+W", () => tabs.Close(selected));
        }
        if (viewModel.CanBookmark)
        {
            Add(viewModel.IsBookmarked ? "Edit bookmark" : "Bookmark this page", "Ctrl+D", () => Dispatcher.BeginInvoke(EditBookmark, DispatcherPriority.Background), "add save favorite");
            AddFor("Add to start page", "", viewModel.AddShortcutCommand, words: "shortcut");
            if (!isPopup && !isPrivate) Add("Put on the desktop as an app", "", MakeApp, "web app install shortcut own window");
            if (viewModel.HasArticle) Add("Reader", "F9", ToggleReader, "article read text only simple view");
            Add("Floating video", "F8", ToggleFloatingVideo, "picture in picture pip small window on top");
            Add("Screenshot of a part", "Ctrl+Shift+S", StartSnip, "picture capture snip save image");
            Add("Screenshot of the whole page", "", SaveWholePage, "picture capture full save image");
            Add("Send to phone", "", () => Dispatcher.BeginInvoke(SendToPhone, DispatcherPriority.Background), "qr code share scan mobile");
        }
        AddFor("Back", "Alt+Left", viewModel.BackCommand);
        AddFor("Forward", "Alt+Right", viewModel.ForwardCommand);
        AddFor("Home", "Alt+Home", viewModel.HomeCommand, words: "start page");
        if (viewModel.IsWebPageShown)
        {
            AddFor("Reload", "F5", viewModel.ReloadOrStopCommand, words: "refresh");
            AddFor("Zoom in", "Ctrl++", viewModel.ZoomInCommand, words: "bigger larger");
            AddFor("Zoom out", "Ctrl+-", viewModel.ZoomOutCommand, words: "smaller");
            if (viewModel.IsZoomed) AddFor("Reset zoom", "Ctrl+0", viewModel.ResetZoomCommand);
        }
        if (!isPopup) AddFor(viewModel.VerticalTabsText, "Ctrl+Shift+,", viewModel.ToggleVerticalTabsCommand, words: "vertical horizontal sidebar list");
        AddFor("Full screen", "F11", viewModel.ToggleFullScreenCommand);
        if (!isPrivate && !isPopup) AddFor(viewModel.BookmarksBarText, "Ctrl+Shift+B", viewModel.ToggleBookmarksBarCommand);
        Add(services.Settings.Current.GlassBars ? "Turn off the glass look" : "Turn on the glass look", "",
            () => services.Settings.Update(current => current with { GlassBars = !current.GlassBars }), "transparent blur bars");
        Add(viewModel.IsDark ? "Use the light theme" : "Use the dark theme", "", () => services.Settings.Update(current => current with { DarkTheme = !current.DarkTheme }), "night day color mode");
        return items;
    }

    private void OnFloatingVideo(object sender, RoutedEventArgs e) => ToggleFloatingVideo();

    private async void ToggleFloatingVideo()
    {
        if (!viewModel.CanBookmark || host.Shown is not { } page) return;
        if (!await page.ToggleFloatingVideoAsync()) viewModel.ShowNotice("Cactus found no video on this page that it can move into a small window.");
    }

    private void OnSnip(object sender, RoutedEventArgs e) => StartSnip();

    private void OnWholePagePicture(object sender, RoutedEventArgs e) => SaveWholePage();

    /// <summary>Puts a picture in the place of the page, because nothing can be drawn over the page itself.</summary>
    private async void StartSnip()
    {
        if (!viewModel.CanBookmark || viewModel.IsSnipping || host.Shown is not { } page) return;
        var image = await page.TakeVisibleAsync();
        if (page != host.Shown || !viewModel.CanBookmark) return;
        if (image is null)
        {
            viewModel.ShowNotice("Cactus couldn't take a picture of this page.");
            return;
        }
        ClosePopups();
        Snip.Image = image;
        viewModel.IsSnipping = true;
        PageKeyboard.Take(this);
        Snip.UpdateLayout();
        Snip.Focus();
    }

    private void OnSnipDone(System.Windows.Media.Imaging.BitmapSource? part)
    {
        EndSnip();
        FocusContentLater();
        if (part is not null) SavePicture(part, "Saved the screenshot.");
    }

    private void EndSnip()
    {
        viewModel.IsSnipping = false;
        Snip.Image = null;
    }

    private async void SaveWholePage()
    {
        if (!viewModel.CanBookmark || host.Shown is not { } page) return;
        if (await page.TakeAllAsync() is { } picture)
            SavePicture(picture.Image, picture.IsCut ? "Saved the screenshot. The page is very long, so its end is missing." : "Saved the screenshot of the whole page.");
        else
            viewModel.ShowNotice("Cactus couldn't take a picture of this page.");
    }

    private async void SavePicture(System.Windows.Media.Imaging.BitmapSource image, string text)
    {
        if (await PictureFiles.SaveAsync(image, host.Current.Title, DateTime.Now) is { } path)
            viewModel.ShowNotice(text, "Show in folder", () => FileActions.ShowInFolder(path));
        else
            viewModel.ShowNotice("Cactus couldn't save the screenshot.");
    }

    private void OnReader(object sender, RoutedEventArgs e) => ToggleReader();

    private async void ToggleReader()
    {
        if (!viewModel.CanBookmark || host.Shown is not { } page) return;
        var colors = new ReaderColors(ColorOf("Background"), ColorOf("Text"), ColorOf("QuietText"), ColorOf("Accent"), ColorOf("Field"), viewModel.IsDark ? "dark" : "light");
        if (await page.ToggleReaderAsync(colors)) page.View.Focus();
        else viewModel.ShowNotice("Cactus found no article on this page.");

        string ColorOf(string name) => FindResource(name) is System.Windows.Media.SolidColorBrush { Color: var color } ? $"rgb({color.R}, {color.G}, {color.B})" : "inherit";
    }

    private void OnSendToPhone(object sender, RoutedEventArgs e) => Dispatcher.BeginInvoke(SendToPhone, DispatcherPriority.Background);

    /// <summary>Shows the address as a QR code, so no server has to know it.</summary>
    private void SendToPhone()
    {
        if (!viewModel.CanBookmark) return;
        var url = host.Current.Url;
        if (QrCode.Create(url) is not { } code)
        {
            viewModel.ShowNotice("The address of this page is too long for a QR code.");
            return;
        }
        PhoneCode.Code = code;
        PhoneAddress.Text = AddressInput.ToDisplay(url);
        PhonePopup.IsOpen = true;
    }

    private void OnBookmark(object sender, RoutedEventArgs e) => EditBookmark();

    private void EditBookmark()
    {
        if (viewModel.EditBookmark() is { } editor) ShowEditor(BookmarkButton, editor);
    }

    private void ShowEditor(UIElement target, BookmarkEditorViewModel editor)
    {
        SaveEditor();
        EditorPopup.IsOpen = false;
        Editor.DataContext = editor;
        EditorPopup.PlacementTarget = target;
        EditorPopup.IsOpen = true;
        PageKeyboard.Take(this);
        Editor.FocusName();
    }

    private async void OnSiteMenu(object sender, RoutedEventArgs e)
    {
        SitePopup.IsOpen = true;
        await viewModel.LoadSitePermissionsAsync();
    }

    private void OnSiteChoice(object sender, RoutedEventArgs e) => SitePopup.IsOpen = false;

    private void OnShield(object sender, RoutedEventArgs e) => ShieldPopup.IsOpen = true;

    private void OnShieldChoice(object sender, RoutedEventArgs e) => ShieldPopup.IsOpen = false;

    private void OnEditorClosed(object? sender, EventArgs e)
    {
        // This comes late, when the next editor can be open already
        if (!EditorPopup.IsOpen) SaveEditor();
    }

    private void SaveEditor()
    {
        var editor = Editor.DataContext as BookmarkEditorViewModel;
        // Each editor saves once, or it would undo later changes
        Editor.DataContext = null;
        editor?.Apply();
    }

    private void UseOwnTitleBar() => WindowChrome.SetWindowChrome(this, new WindowChrome
    {
        CaptionHeight = TitleBar.Height - 6,
        ResizeBorderThickness = new Thickness(6),
        // Windows keeps its own edges here. The web page would cover edges inside the window.
        NonClientFrameEdges = NonClientFrameEdges.Left | NonClientFrameEdges.Right | NonClientFrameEdges.Bottom,
        UseAeroCaptionButtons = false
    });

    private void UpdateFullScreen()
    {
        if (viewModel.IsFullScreen == IsInFullScreen) return;
        var chrome = viewModel.IsFullScreen ? Visibility.Collapsed : Visibility.Visible;
        TitleBar.Visibility = chrome;
        Toolbar.Visibility = chrome;
        LoadingLine.Visibility = chrome;
        SideBar.Visibility = Strip.IsVertical ? chrome : Visibility.Collapsed;
        UpdateAppBar();
        if (viewModel.IsFullScreen)
        {
            stateBeforeFullScreen = WindowState;
            WindowChrome.SetWindowChrome(this, null);
            // A maximized window only covers the taskbar if it is maximized again without a frame
            WindowState = WindowState.Normal;
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            WindowState = WindowState.Maximized;
            ShowFullScreenHint();
        }
        else
        {
            HideFullScreenHint();
            WindowState = WindowState.Normal;
            WindowStyle = WindowStyle.SingleBorderWindow;
            ResizeMode = ResizeMode.CanResize;
            UseOwnTitleBar();
            WindowState = stateBeforeFullScreen;
        }
        UpdateMargin();
    }

    /// <summary>Without the hint, a page could cover the screen and look like something else.</summary>
    private void ShowFullScreenHint()
    {
        FullScreenHintText.Text = host.Current.WantsFullScreen ? "Press Esc to leave full screen" : "Press F11 to leave full screen";
        FullScreenHint.IsOpen = true;
        hintTimer.Start();
    }

    private void HideFullScreenHint()
    {
        hintTimer.Stop();
        FullScreenHint.IsOpen = false;
    }

    private void UpdateMargin() => Root.Margin =
        new Thickness(0, WindowState == WindowState.Maximized && !IsInFullScreen ? MaximizedOverhang : 0, 0, 0);

    private void UpdateWindowTheme()
    {
        var isGlass = services.Settings.Current.GlassBars;
        // Without it, the window never was anything else than solid
        if (isGlass || hadGlass) GlassWindow.Apply(this, PageArea, isGlass);
        hadGlass = isGlass;
        var dark = services.Settings.Current.DarkTheme ? 1 : 0;
        // Older Windows versions don't know this and keep the light frame
        _ = DwmSetWindowAttribute(new WindowInteropHelper(this).Handle, UseImmersiveDarkMode, ref dark, sizeof(int));
    }

    private void OnAddressFocused(object sender, KeyboardFocusChangedEventArgs e)
    {
        // Closing the context menu brings the focus back, and must not undo what was typed
        if (e.OldFocus is System.Windows.Controls.MenuItem or System.Windows.Controls.ContextMenu) return;
        viewModel.StartEditing();
        AddressBox.SelectAll();
    }

    private void OnAddressLeft(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (AddressBox.ContextMenu?.IsOpen != true) viewModel.StopEditing();
    }

    /// <summary>The first click selects the whole address, so typing replaces it.</summary>
    private void OnAddressPressed(object sender, MouseButtonEventArgs e)
    {
        if (AddressBox.IsKeyboardFocusWithin) return;
        AddressBox.Focus();
        e.Handled = true;
    }

    private void OnAddressKeyFirst(object sender, KeyEventArgs e) => SuggestionsPopup.HandleKey(AddressBox, viewModel.AddressSuggestions, e);

    private void OnAddressKey(object sender, KeyEventArgs e)
    {
        if (e.Key is not (Key.Enter or Key.Escape)) return;
        if (e.Key == Key.Enter) viewModel.GoCommand.Execute(null);
        else viewModel.StopEditing();
        FocusContent();
        e.Handled = true;
    }

    private void OnMenu(object sender, RoutedEventArgs e)
    {
        MenuButton.ContextMenu!.PlacementTarget = MenuButton;
        MenuButton.ContextMenu.Placement = PlacementMode.Bottom;
        MenuButton.ContextMenu.IsOpen = true;
    }

    private void OnNewTab(object sender, RoutedEventArgs e) => tabs.Add(StartPage.Url);

    private void OnNewWindow(object sender, RoutedEventArgs e) => new BrowserWindow(services).Show();

    private void OnNewPrivateWindow(object sender, RoutedEventArgs e) => new BrowserWindow(services, isPrivate: true).Show();

    private void OnMinimize(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void OnMaximize(object sender, RoutedEventArgs e) =>
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    private void OnClose(object sender, RoutedEventArgs e) => Close();

    private const int UseImmersiveDarkMode = 20;

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);
}
