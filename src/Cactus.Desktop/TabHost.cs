using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Cactus.Browser;
using Cactus.Core.Tabs;
using Cactus.Desktop.ViewModels;
using Microsoft.Web.WebView2.Core;

namespace Cactus.Desktop;

/// <summary>Gives every tab of a window its page, and shows the page of the selected one.</summary>
public sealed class TabHost : IDisposable
{
    private readonly Panel panel;
    private readonly BrowserServices services;
    private readonly TabList tabs;
    private readonly OpenWindow openPopup;
    private readonly bool isPopup;
    private readonly bool isPrivate;
    private readonly Dictionary<long, WebViewPage> pages = [];
    private readonly DispatcherTimer sleepTimer = new(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(30) };

    // When each page was last seen
    private readonly Dictionary<WebViewPage, long> seen = [];

    // Their tabs are closed, but their downloads still run
    private readonly List<WebViewPage> leaving = [];
    private WebViewPage? shown;
    private bool opensFromPage;

    /// <param name="panel">The place for the pages, one on top of the other.</param>
    /// <param name="openPopup">Opens a small window of its own.</param>
    /// <param name="isPopup">This is such a window, so its only page was opened by another one.</param>
    public TabHost(Panel panel, BrowserServices services, TabList tabs, OpenWindow openPopup, bool isPopup, bool isPrivate)
    {
        this.panel = panel;
        this.services = services;
        this.tabs = tabs;
        this.openPopup = openPopup;
        this.isPopup = isPopup;
        this.isPrivate = isPrivate;
        services.Downloads.Changed += OnDownloadsChanged;
        opensFromPage = isPopup;
        tabs.Changed += (_, _) => Sync();
        Sync();
        opensFromPage = false;
        sleepTimer.Tick += async (_, _) => await PutToSleepAsync(Environment.TickCount64);
        sleepTimer.Start();
    }

    public CurrentPage Current { get; } = new();

    /// <summary>Something about the page of a tab changed.</summary>
    public event Action<long, WebViewPage>? PageChanged;

    /// <summary>The user chose to open a link in a private window.</summary>
    public event Action<string>? PrivateWindowRequested;

    /// <summary>Closing the window would stop them.</summary>
    public bool HasActiveDownloads => pages.Values.Concat(leaving).Any(services.Downloads.HasActive);

    /// <summary>Waits until the selected page has its engine, and returns it.</summary>
    public async Task<WebViewPage> GetStartedPageAsync()
    {
        var page = shown!;
        await page.StartAsync(services.Environment);
        return page;
    }

    public void Focus() => shown?.View.Focus();

    public void SetDark(bool dark)
    {
        foreach (var page in pages.Values) page.SetDark(dark);
    }

    public void SetStrictTracking(bool strict)
    {
        foreach (var page in pages.Values) page.SetStrictTracking(strict);
    }

    public bool IsMuted(long tab) => pages.TryGetValue(tab, out var page) && page.IsMuted;

    public void ToggleMute(long tab)
    {
        if (pages.TryGetValue(tab, out var page)) page.IsMuted = !page.IsMuted;
    }

    internal bool IsAsleep(long tab) => pages[tab].IsAsleep;

    /// <summary>Looks for pages that were hidden for long enough. A page that a site wakes up goes back to sleep the next time.</summary>
    /// <param name="now">Milliseconds, as in <see cref="Environment.TickCount64"/>.</param>
    internal async Task PutToSleepAsync(long now)
    {
        var minutes = services.Settings.Current.SleepAfterMinutes;
        if (minutes == 0) return;
        foreach (var page in pages.Values.ToList())
        {
            if (page == shown || now - seen.GetValueOrDefault(page, now) < minutes * 60_000L || services.Downloads.HasActive(page)) continue;
            await page.SleepAsync();
        }
    }

    public void Dispose()
    {
        sleepTimer.Stop();
        Current.SwitchTo(null);
        services.Downloads.Changed -= OnDownloadsChanged;
        foreach (var page in pages.Values.Concat(leaving))
        {
            services.Downloads.Release(page);
            page.Dispose();
        }
        pages.Clear();
        seen.Clear();
        leaving.Clear();
    }

    private void Sync()
    {
        foreach (var tab in tabs.State.Tabs)
        {
            if (!pages.ContainsKey(tab.Id)) pages.Add(tab.Id, CreatePage(tab));
        }
        // Before the old pages go, so there is always something to see
        Show(tabs.State.SelectedId is { } id ? pages[id] : null);
        foreach (var closed in pages.Keys.Where(id => tabs.State.Find(id) is null).ToList())
        {
            pages.Remove(closed, out var page);
            if (services.Downloads.HasActive(page!))
            {
                leaving.Add(page!);
                page!.Empty();
            }
            else
            {
                Remove(page!);
            }
        }
    }

    private void Remove(WebViewPage page)
    {
        seen.Remove(page);
        services.Downloads.Release(page);
        panel.Children.Remove(page.View);
        page.Dispose();
    }

    private void OnDownloadsChanged(object? sender, EventArgs e)
    {
        // Later, because the engine is still speaking about the download
        if (leaving.Count > 0) panel.Dispatcher.BeginInvoke(RemoveFinished);
    }

    private void RemoveFinished()
    {
        foreach (var page in leaving.Where(page => !services.Downloads.HasActive(page)).ToList())
        {
            leaving.Remove(page);
            Remove(page);
        }
    }

    private void Show(WebViewPage? page)
    {
        if (page == shown) return;
        var before = shown;
        shown = page;
        if (page is not null)
        {
            page.Wake();
            page.View.Visibility = Visibility.Visible;
            Start(page);
        }
        if (before is not null)
        {
            before.View.Visibility = Visibility.Hidden;
            seen[before] = Environment.TickCount64;
        }
        Current.SwitchTo(page);
    }

    /// <summary>Restored tabs and tabs in the background only cost memory after this.</summary>
    private Task Start(WebViewPage page)
    {
        if (page.View.Parent is null) panel.Children.Add(page.View);
        return page.StartAsync(services.Environment);
    }

    private WebViewPage CreatePage(TabInfo tab)
    {
        var page = new WebViewPage(tab.Url, tab.Title, opensFromPage, isPrivate, services.Blocker, services.Https, (url, features) => OpenFromPageAsync(tab.Id, url, features));
        seen[page] = Environment.TickCount64;
        page.View.Visibility = Visibility.Hidden;
        page.SetDark(services.Settings.Current.DarkTheme);
        page.SetStrictTracking(services.Settings.Current.StrictTracking);
        // Not inside the event of the page, which can't be removed while it is speaking
        page.CloseRequested += (_, _) => panel.Dispatcher.BeginInvoke(() => tabs.Close(tab.Id));
        page.DownloadStarted += (_, operation) =>
        {
            services.Downloads.Add(page, operation, isPrivate);
            // The page only opened this tab for the file
            if (page.IsEmptyWindow && !isPopup) panel.Dispatcher.BeginInvoke(() => tabs.Close(tab.Id));
        };
        if (!isPopup) page.LinkChosen += (_, link) => OpenLink(tab.Id, link);
        if (!isPrivate)
        {
            page.Visited += (_, _) => services.Library.AddVisit(page.Url, page.Title, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
            page.Retitled += (_, _) => services.Library.SetTitle(page.Url, page.Title);
            page.IconFound += services.Icons.Add;
        }
        page.Changed += (_, _) =>
        {
            tabs.Update(tab.Id, page.Url, page.Title);
            PageChanged?.Invoke(tab.Id, page);
        };
        return page;
    }

    /// <summary>Opens a tab that loads its page now, without showing it.</summary>
    public void OpenInBackground(string url, long? parentId = null) => Start(pages[tabs.Add(url, parentId, inBackground: true).Id]);

    private void OpenLink(long tab, LinkChoice link)
    {
        if (link.InPrivateWindow) PrivateWindowRequested?.Invoke(link.Url);
        else OpenInBackground(link.Url, tab);
    }

    private async Task<WebViewPage> OpenFromPageAsync(long opener, string url, CoreWebView2WindowFeatures features)
    {
        // Only pop-ups such as sign-in windows ask for a size
        if (features.HasSize || isPopup) return await openPopup(url, features);
        opensFromPage = true;
        TabInfo tab;
        try
        {
            tab = tabs.Add(url, parentId: opener, inBackground: GetAsyncKeyState(ControlKey) < 0);
        }
        finally
        {
            opensFromPage = false;
        }
        var page = pages[tab.Id];
        await Start(page);
        return page;
    }

    private const int ControlKey = 0x11;

    // The keyboard state of WPF is old while a web page has the focus
    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int key);
}
