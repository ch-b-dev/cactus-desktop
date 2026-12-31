using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Windows;
using System.Windows.Controls;
using Cactus.AdBlock;
using Cactus.Browser;
using Cactus.Core;
using Cactus.Core.Library;
using Cactus.Core.Storage;
using Cactus.Core.Tabs;
using Cactus.Desktop;

namespace Cactus.Tests;

/// <summary>Real tabs with the real engine, in a window outside the screen that never takes the focus.</summary>
public sealed class TabHostTests : IDisposable
{
    private readonly string folder = Directory.CreateTempSubdirectory("cactus-tabs-").FullName;
    private readonly HttpListener server = new();
    private readonly string address;
    private readonly System.Collections.Concurrent.ConcurrentBag<string> requests = [];
    private BrowserServices services = null!;

    public TabHostTests()
    {
        using (var probe = new TcpListener(IPAddress.Loopback, 0))
        {
            probe.Start();
            address = $"http://localhost:{((IPEndPoint)probe.LocalEndpoint).Port}/";
        }
        server.Prefixes.Add(address);
        server.Start();
        _ = ServeAsync();
    }

    public void Dispose()
    {
        server.Close();
        try
        {
            Directory.Delete(folder, recursive: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // The engine can hold a file for a moment longer
        }
    }

    [Fact]
    public async Task APageThatClosesItselfOnlyClosesItsTab() => await RunAsync(async (tabs, host, window) =>
    {
        var closed = false;
        window.Closed += (_, _) => closed = true;
        tabs.Add(address + "first");
        var second = tabs.Add(address + "second");
        await WaitAsync(() => host.Current.Title == "second");
        await (await host.GetStartedPageAsync()).View.ExecuteScriptAsync("window.close()");
        await WaitAsync(() => tabs.State.Find(second.Id) is null);
        await WaitAsync(() => host.Current.Title == "first");
        Assert.False(closed);
    });

    [Fact]
    public async Task OnlyOpenedTabsStartAnEngine() => await RunAsync(async (tabs, host, window) =>
    {
        var first = tabs.Add(address + "first");
        var later = tabs.Add(address + "later", inBackground: true);
        await WaitAsync(() => host.Current.Title == "first");
        Assert.Single(((Panel)window.Content).Children);
        tabs.Select(later.Id);
        Assert.False(host.Current.IsShown);
        await WaitAsync(() => host.Current.Title == "later" && host.Current.IsShown);
        Assert.Equal("first", tabs.State.Find(first.Id)?.Title);
        Assert.Equal(2, ((Panel)window.Content).Children.Count);
    });

    [Fact]
    public async Task TabsCanCloseWhileTheirEngineStarts() => await RunAsync(async (tabs, host, _) =>
    {
        tabs.Add(address + "stays");
        for (var i = 0; i < 4; i++) tabs.Close(tabs.Add(address + "gone").Id);
        await WaitAsync(() => host.Current.Title == "stays");
        Assert.Single(tabs.State.Tabs);
    });

    private const string OwnRules = "/banner.js\n/adframe\n/track$ping\n/beacon$xmlhttprequest\n/popad$popup\nlocalhost##.ad\nlocalhost##:not-a-selector(x)\nlocalhost##div[id^=\"sponsor\"]";

    private const string AdPage = """
        <div class=ad id=one>ad</div><div id=sponsor1>ad</div><p id=text>text</p><script src=/banner.js></script><script src=/fine.js></script>
        <iframe src=/adframe></iframe><iframe src=/goodframe></iframe>
        <script>fetch("/beacon").then(r => window.answer = r.status); navigator.sendBeacon("/track", "x"); fetch("/data");</script>
        """;

    [Fact]
    public async Task AdsAndTrackersNeverReachTheirServer() => await RunAsync(async (tabs, host, _) =>
    {
        tabs.Add(address + "ads");
        await WaitAsync(() => host.Current.Title == "ads" && host.Current.BlockedCount == 4 && requests.Contains("/goodframe") && requests.Contains("/data"));
        await Task.Delay(300);
        Assert.Contains("/fine.js", requests);
        Assert.DoesNotContain("/banner.js", requests);
        Assert.DoesNotContain("/adframe", requests);
        Assert.DoesNotContain("/track", requests);
        Assert.DoesNotContain("/beacon", requests);
        var view = (await host.GetStartedPageAsync()).View;
        Assert.Equal("\"none none block 403\"", await view.ExecuteScriptAsync(
            "[one, sponsor1, text].map(e => getComputedStyle(e).display).join(' ') + ' ' + window.answer"));

        // An address that is an ad inside other pages can still be opened by itself
        tabs.Add(address + "adframe");
        await WaitAsync(() => host.Current.Title == "adframe" && requests.Contains("/adframe"));
    });

    [Fact]
    public async Task AdWindowsAreBlockedAfterAClick() => await RunAsync(async (tabs, host, _) =>
    {
        var blocked = new List<string>();
        host.Current.PopupBlocked += (_, url) => blocked.Add(url);
        tabs.Add(address + "opener");
        await WaitAsync(() => host.Current.Title == "opener");
        var page = (await host.GetStartedPageAsync()).View.CoreWebView2;
        Task ClickAsync(string script) => page.CallDevToolsProtocolMethodAsync(
            "Runtime.evaluate", System.Text.Json.JsonSerializer.Serialize(new { expression = script, userGesture = true }));

        await ClickAsync("window.open('/popad'); 0");
        await WaitAsync(() => blocked.Count == 1);
        Assert.Single(tabs.State.Tabs);

        // An empty window that turns into an ad
        await ClickAsync("{ const w = window.open('about:blank'); setTimeout(() => w.location = '/popad?2', 300); }");
        await WaitAsync(() => tabs.State.Tabs.Count == 2);
        await WaitAsync(() => tabs.State.Tabs.Count == 1);
        Assert.DoesNotContain("/popad", requests);

        await ClickAsync("{ const w = window.open('about:blank'); setTimeout(() => w.location = '/wanted', 300); }");
        await WaitAsync(() => host.Current.Title == "wanted" && tabs.State.Tabs.Count == 2);
    });

    [Fact]
    public async Task NothingIsBlockedOnAnAllowedSite() => await RunAsync(async (tabs, host, _) =>
    {
        services.Blocker.Apply(new BlockSettings(true, ["localhost"], [], OwnRules));
        tabs.Add(address + "ads");
        await WaitAsync(() => requests.Contains("/banner.js") && requests.Contains("/adframe") && requests.Contains("/track"));
        var view = (await host.GetStartedPageAsync()).View;
        Assert.Equal("\"block\"", await view.ExecuteScriptAsync("getComputedStyle(one).display"));
        Assert.Equal(0, host.Current.BlockedCount);

        // The same page after switching blocking off and on again
        services.Blocker.Apply(new BlockSettings(false, [], [], OwnRules));
        host.Current.Reload();
        await WaitAsync(() => requests.Count(path => path == "/banner.js") == 2);
        services.Blocker.Apply(new BlockSettings(true, [], [], OwnRules));
        await services.Blocker.Ready;
        host.Current.Reload();
        await WaitAsync(() => host.Current.BlockedCount == 4);
        Assert.Equal(2, requests.Count(path => path == "/banner.js"));
    });

    private async Task ServeAsync()
    {
        try
        {
            while (true)
            {
                var context = await server.GetContextAsync();
                requests.Add(context.Request.Url!.AbsolutePath);
                if (context.Request.Url!.AbsolutePath.EndsWith(".bin", StringComparison.Ordinal))
                {
                    _ = SendSlowlyAsync(context.Response);
                    continue;
                }
                context.Response.ContentType = "text/html";
                var title = context.Request.Url!.AbsolutePath.Trim('/');
                await context.Response.OutputStream.WriteAsync(System.Text.Encoding.UTF8.GetBytes($"<title>{title}</title>" + (title.StartsWith("ads", StringComparison.Ordinal) ? AdPage : "")));
                context.Response.Close();
            }
        }
        catch (Exception e) when (e is HttpListenerException or ObjectDisposedException)
        {
            // The test is over
        }
    }

    /// <summary>A file of 100,000 bytes that takes about two seconds.</summary>
    private static async Task SendSlowlyAsync(HttpListenerResponse response)
    {
        try
        {
            response.ContentType = "application/octet-stream";
            response.ContentLength64 = 100_000;
            for (var i = 0; i < 20; i++)
            {
                await response.OutputStream.WriteAsync(new byte[5000]);
                await response.OutputStream.FlushAsync();
                await Task.Delay(100);
            }
            response.Close();
        }
        catch (Exception e) when (e is HttpListenerException or ObjectDisposedException)
        {
            // The download was cancelled
        }
    }

    /// <summary>Runs a script as if the user had clicked, which pages need to open a tab.</summary>
    private static async Task ClickAsync(WebViewPage page, string script) =>
        await page.View.CoreWebView2.CallDevToolsProtocolMethodAsync(
            "Runtime.evaluate", System.Text.Json.JsonSerializer.Serialize(new { expression = script, userGesture = true }));

    /// <summary>The page of the selected tab. Its downloads go into the folder of the test.</summary>
    private async Task<WebViewPage> GetPageAsync(TabHost host, string title)
    {
        await WaitAsync(() => host.Current.Title == title);
        var page = await host.GetStartedPageAsync();
        page.View.CoreWebView2.Profile.DefaultDownloadFolderPath = folder;
        return page;
    }

    [Fact]
    public async Task ATabIsMutedAndStaysMuted() => await RunAsync(async (tabs, host, _) =>
    {
        var later = tabs.Add(address + "later", inBackground: true);
        var tab = tabs.Add(address + "sound");
        var heard = new List<(bool Playing, bool Muted)>();
        host.PageChanged += (id, page) =>
        {
            if (id == tab.Id) heard.Add((page.IsPlayingAudio, page.IsMuted));
        };
        var sound = await GetPageAsync(host, "sound");
        // Muted first, so the test makes no noise
        host.ToggleMute(tab.Id);
        Assert.True(sound.View.CoreWebView2.IsMuted);
        await ClickAsync(sound, "{ const c = new AudioContext(), o = c.createOscillator(); o.connect(c.destination); o.start(); } 0");
        await WaitAsync(() => heard.Contains((true, true)));
        host.Current.Navigate(address + "next");
        await WaitAsync(() => host.Current.Title == "next");
        Assert.True(sound.View.CoreWebView2.IsMuted && host.IsMuted(tab.Id));
        host.ToggleMute(tab.Id);
        Assert.False(sound.View.CoreWebView2.IsMuted);

        // A tab without an engine remembers it
        host.ToggleMute(later.Id);
        tabs.Select(later.Id);
        Assert.True((await GetPageAsync(host, "later")).View.CoreWebView2.IsMuted);
    });

    [Fact]
    public async Task TwoTabsCanBeSeenTogether() => await RunAsync(async (tabs, host, window) =>
    {
        var left = tabs.Add(address + "left");
        var leftPage = await GetPageAsync(host, "left");
        var right = tabs.Add(address + "right");
        var rightPage = await GetPageAsync(host, "right");
        var third = tabs.Add(address + "third");
        await GetPageAsync(host, "third");
        bool IsSeen(WebViewPage page) => page.View.Visibility == Visibility.Visible;
        tabs.Select(left.Id);
        host.OpenSplit(left.Id, right.Id);
        Assert.True(IsSeen(leftPage) && IsSeen(rightPage));
        Assert.Equal(right.Id, host.BesideId);
        // What the user sees never falls asleep
        await host.PutToSleepAsync(Environment.TickCount64 + 60 * 60_000);
        Assert.False(host.IsAsleep(left.Id) || host.IsAsleep(right.Id));
        Assert.True(host.IsAsleep(third.Id));
        // Other tabs are alone, and the pair comes back
        tabs.Select(third.Id);
        Assert.False(IsSeen(leftPage) || IsSeen(rightPage));
        Assert.Null(host.BesideId);
        tabs.Select(right.Id);
        Assert.True(IsSeen(leftPage) && IsSeen(rightPage));
        Assert.Equal("right", host.Current.Title);
        // The start page is drawn by the app
        rightPage.Navigate(StartPage.Url);
        Assert.False(IsSeen(rightPage));
        rightPage.Navigate(address + "again");
        await WaitAsync(() => host.Current.Title == "again");
        Assert.True(IsSeen(rightPage));
        tabs.Close(right.Id);
        Assert.Null(host.Split);
        Assert.Equal(2, ((Panel)window.Content).Children.Count);
    });

    [Fact]
    public async Task ADownloadOutlivesItsTab() => await RunAsync(async (tabs, host, window) =>
    {
        tabs.Add(address + "stays");
        var second = tabs.Add(address + "second");
        var page = await GetPageAsync(host, "second");
        await ClickAsync(page, "location.href = '/slow.bin'");
        await WaitAsync(() => services.Downloads.HasActive(page));
        tabs.Close(second.Id);
        Assert.True(host.HasActiveDownloads);
        Assert.Equal(2, ((Panel)window.Content).Children.Count);
        await WaitAsync(() => services.Downloads.Items is [{ State: DownloadState.Done }]);
        Assert.Equal(100_000, new FileInfo(services.Downloads.Items[0].Path).Length);
        Assert.False(host.HasActiveDownloads);
        await WaitAsync(() => ((Panel)window.Content).Children.Count == 1);
    });

    [Fact]
    public async Task DownloadsPauseGoOnAndCancel() => await RunAsync(async (tabs, host, _) =>
    {
        tabs.Add(address + "page");
        var page = await GetPageAsync(host, "page");
        await ClickAsync(page, "location.href = '/slow.bin'");
        await WaitAsync(() => services.Downloads.Items is [{ Received: > 0 }]);
        var id = services.Downloads.Items[0].Id;
        services.Downloads.Pause(id);
        await WaitAsync(() => services.Downloads.Items[0].State == DownloadState.Paused);
        Assert.True(services.Downloads.CanResume(id));
        Assert.True(host.HasActiveDownloads);
        services.Downloads.Resume(id);
        await WaitAsync(() => services.Downloads.Items[0].State == DownloadState.Running);
        services.Downloads.Cancel(id);
        Assert.Equal(DownloadState.Cancelled, services.Downloads.Items[0].State);
        Assert.False(host.HasActiveDownloads);
        await WaitAsync(() => Directory.GetFiles(folder, "*slow*").Length == 0 && Directory.GetFiles(folder, "*.crdownload").Length == 0);
    });

    [Fact]
    public async Task ATabThatOnlyDownloadsClosesAgain() => await RunAsync(async (tabs, host, _) =>
    {
        tabs.Add(address + "page");
        var page = await GetPageAsync(host, "page");
        await ClickAsync(page, "window.open('/slow.bin')");
        await WaitAsync(() => services.Downloads.Items.Count == 1);
        await WaitAsync(() => tabs.State.Tabs.Count == 1);
        await WaitAsync(() => services.Downloads.Items[0].State == DownloadState.Done);
        Assert.Equal("page", host.Current.Title);
    });

    [Fact]
    public async Task VisitsAreRecordedOnceWithTheirTitle() => await RunAsync(async (tabs, host, _) =>
    {
        tabs.Add(address + "first");
        var page = await GetPageAsync(host, "first");
        var reloaded = new TaskCompletionSource();
        page.View.CoreWebView2.NavigationCompleted += (_, _) => reloaded.TrySetResult();
        host.Current.Reload();
        await reloaded.Task.WaitAsync(TimeSpan.FromSeconds(15));
        // As sites do that never load a new page
        await ClickAsync(page, "history.pushState(null, '', '/inside'); document.title = 'Inside'");
        await WaitAsync(() => host.Current.Title == "Inside");
        tabs.Add(StartPage.Url);
        var entries = (await services.Library.SearchHistoryAsync("", 10)).Select(entry => (entry.Url, entry.Title, entry.Visits)).ToHashSet();
        Assert.Equal(new HashSet<(string, string, int)> { (address + "first", "first", 1), (address + "inside", "Inside", 1) }, entries);
        await page.ClearHistoryAsync(DateTime.UnixEpoch);
    });

    [Fact]
    public async Task PrivateTabsShareNothingAndLeaveNothing() => await RunAsync(async (tabs, host, window) =>
    {
        const string save = "document.cookie = 'a=1; max-age=9999'; localStorage.b = 2; caches.open('c'); document.cookie";
        const string read = "document.cookie + (localStorage.b || '')";
        tabs.Add(address + "normal");
        await (await GetPageAsync(host, "normal")).View.ExecuteScriptAsync(save);
        await services.Library.FlushAsync();
        for (var session = 0; session < 2; session++)
        {
            var privateTabs = new TabList(services.Ids);
            var privateHost = new TabHost((Panel)window.Content, services, privateTabs, (_, _) => throw new InvalidOperationException(), isPopup: false, isPrivate: true);
            privateTabs.Add(address + "private1");
            var page = await GetPageAsync(privateHost, "private1");
            Assert.True(page.View.CoreWebView2.Profile.IsInPrivateModeEnabled);
            // Nothing from normal tabs, and nothing from the private session before
            Assert.Equal("\"\"", await page.View.ExecuteScriptAsync(read));
            await page.View.ExecuteScriptAsync(save);
            privateTabs.Add(address + "private2");
            page = await GetPageAsync(privateHost, "private2");
            Assert.Equal("\"a=12\"", await page.View.ExecuteScriptAsync(read));
            await ClickAsync(page, "location.href = '/slow.bin'");
            await WaitAsync(() => services.Downloads.Items is [{ IsPrivate: true }]);
            privateHost.Dispose();
            services.Downloads.ForgetPrivate();
            Assert.Empty(services.Downloads.Items);
        }
        Assert.Equal(["normal"], (await services.Library.SearchHistoryAsync("", 10)).Select(entry => entry.Title));
        await services.Library.FlushAsync();
        Assert.Empty(BrowserDatabase.Open(Path.Combine(folder, "library.db")).LoadDownloads());
    });

    [Fact]
    public async Task HiddenTabsFallAsleepAndWakeUp() => await RunAsync(async (tabs, host, _) =>
    {
        var first = tabs.Add(address + "first");
        await WaitAsync(() => host.Current.Title == "first" && !host.Current.IsLoading);
        var page = await host.GetStartedPageAsync();
        await page.View.ExecuteScriptAsync("setInterval(() => window.n = (window.n || 0) + 1, 20)");
        var second = tabs.Add(address + "second");
        await WaitAsync(() => host.Current.Title == "second" && !host.Current.IsLoading);
        await host.PutToSleepAsync(Environment.TickCount64 + 14 * 60_000);
        Assert.False(host.IsAsleep(first.Id));
        var later = Environment.TickCount64 + 16 * 60_000;
        await host.PutToSleepAsync(later);
        Assert.True(host.IsAsleep(first.Id));
        Assert.False(host.IsAsleep(second.Id));
        tabs.Select(first.Id);
        Assert.False(host.IsAsleep(first.Id));
        var before = int.Parse(await page.View.ExecuteScriptAsync("window.n"));
        await Task.Delay(500);
        Assert.True(int.Parse(await page.View.ExecuteScriptAsync("window.n")) > before);

        // A site that may show notifications has to go on
        await page.View.CoreWebView2.Profile.SetPermissionStateAsync(
            Microsoft.Web.WebView2.Core.CoreWebView2PermissionKind.Notifications, address, Microsoft.Web.WebView2.Core.CoreWebView2PermissionState.Allow);
        tabs.Select(second.Id);
        await host.PutToSleepAsync(later);
        Assert.False(host.IsAsleep(first.Id));
        await page.View.CoreWebView2.Profile.SetPermissionStateAsync(
            Microsoft.Web.WebView2.Core.CoreWebView2PermissionKind.Notifications, address, Microsoft.Web.WebView2.Core.CoreWebView2PermissionState.Default);
        services.Settings.Update(current => current with { SleepAfterMinutes = 0 });
        await host.PutToSleepAsync(later);
        Assert.False(host.IsAsleep(first.Id));
        services.Settings.Update(current => current with { SleepAfterMinutes = 5 });
        await host.PutToSleepAsync(later);
        Assert.True(host.IsAsleep(first.Id));
    });

    private Task RunAsync(Func<TabList, TabHost, Window, Task> test) => InterfaceThread.RunAsync(async () =>
    {
        var environment = await BrowserEnvironment.CreateAsync(Path.Combine(folder, "web"));
        var library = await LibraryService.LoadAsync(BrowserDatabase.Open(Path.Combine(folder, "library.db")));
        using var blocker = new AdBlocker(new FilterStore(Path.Combine(folder, "lists"), new HttpClient()));
        blocker.Apply(new BlockSettings(true, [], [], OwnRules));
        services = new BrowserServices(
            environment,
            new SettingsService(new SettingsStore(Path.Combine(folder, "settings.json")), new AppSettings()),
            new SessionService(Path.Combine(folder, "browser.db"), TimeSpan.Zero),
            library, new DownloadService(library), blocker, new HttpsFirst(), new IdSource(),
            new SearchSuggestions(new FakeWeb()), FakeWeb.NoUpdates(), new SiteIcons());
        var panel = new Grid();
        var window = new Window
        {
            Content = panel, Left = -4000, Top = -4000, Width = 400, Height = 300,
            WindowStartupLocation = WindowStartupLocation.Manual, ShowActivated = false, ShowInTaskbar = false
        };
        window.Show();
        var tabs = new TabList(services.Ids);
        var host = new TabHost(panel, services, tabs, (_, _) => throw new InvalidOperationException("No pop-ups here"), isPopup: false, isPrivate: false);
        try
        {
            await test(tabs, host, window);
        }
        finally
        {
            host.Dispose();
            window.Close();
        }
    });

    private static async Task WaitAsync(Func<bool> condition)
    {
        for (var i = 0; i < 300 && !condition(); i++) await Task.Delay(50);
        Assert.True(condition());
    }
}
