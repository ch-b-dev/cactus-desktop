using System.IO;
using System.Net.Http;
using System.Windows;
using Cactus.AdBlock;
using Cactus.Browser;
using Cactus.Core;
using Cactus.Core.Library;
using Cactus.Core.Storage;
using Cactus.Core.Tabs;
using Cactus.Core.Updates;
using Microsoft.Web.WebView2.Core;

namespace Cactus.Desktop;

public partial class App : Application
{
    private SingleInstance? instance;
    private BrowserServices? services;
    private AdBlocker? blocker;
    private AppFolders folders = AppFolders.Default;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        try
        {
            await StartAsync(e.Args);
        }
        catch (WebView2RuntimeNotFoundException)
        {
            var answer = MessageBox.Show(
                "Cactus needs the Microsoft Edge WebView2 Runtime, which isn't installed on this PC.\n\nOpen Microsoft's download page?",
                "Cactus", MessageBoxButton.YesNo, MessageBoxImage.Warning);
            if (answer == MessageBoxResult.Yes)
                SystemBrowser.Open("https://developer.microsoft.com/microsoft-edge/webview2/");
            Shutdown(1);
        }
        catch (Exception error)
        {
            MessageBox.Show($"Cactus couldn't start.\n\n{error.Message}", "Cactus", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
        }
    }

    private async Task StartAsync(string[] args)
    {
        // A second folder is a completely separate browser, for example for tests
        var options = StartOptions.Parse(args);
        if (options.DataFolder is { } other) folders = new AppFolders(Path.GetFullPath(other));
        instance = new SingleInstance(folders.Root);
        if (!instance.IsFirst)
        {
            // The first process can be stuck or about to close
            if (!await instance.AskFirstAsync(options.Request))
                MessageBox.Show("Cactus is already running but doesn't answer. Close it and try again.", "Cactus", MessageBoxButton.OK, MessageBoxImage.Warning);
            Shutdown();
            return;
        }

        var store = new SettingsStore(folders.Settings);
        var session = new SessionService(folders.Database, TimeSpan.FromMilliseconds(500));
        // These don't need each other, so they run at the same time
        var loadingSettings = store.LoadAsync();
        var loadingTabs = session.LoadAsync();
        var icons = new SiteIcons(folders.Icons, new IconFinder());
        var loadingIcons = icons.LoadAsync();
        var loadingEngine = BrowserEnvironment.CreateAsync(folders.WebData);
        var settings = new SettingsService(store, await loadingSettings);
        var https = new HttpsFirst { IsEnabled = settings.Current.HttpsFirst };
        settings.Changed += (_, _) => https.IsEnabled = settings.Current.HttpsFirst;
        // The lists load in the background, while the rest starts
        blocker = new AdBlocker(new FilterStore(folders.Filters, MakeClient()));
        ApplyBlocking();
        settings.Changed += (_, _) => ApplyBlocking();
        void ApplyBlocking() => blocker.Apply(new BlockSettings(
            settings.Current.BlockAds, settings.Current.AllowedSites, settings.Current.CustomLists, settings.Current.OwnRules));
        _ = blocker.KeepUpToDateAsync();
        var environment = await loadingEngine;
        var saved = await loadingTabs;
        var library = await LibraryService.LoadAsync(session.Database);
        settings.Changed += (_, _) => ThemeManager.Apply(Resources, settings.Current);
        ThemeManager.Apply(Resources, settings.Current);
        await loadingIcons;
        icons.Follow(settings, library);

        services = new BrowserServices(environment, settings, session, library, new DownloadService(library), blocker, https, new IdSource(HighestId(saved)),
            new SearchSuggestions(), AppUpdate.Create(folders, MakeClient(), InstallUpdate), icons) { Folders = folders };
        SessionEnding += (_, _) => services.IsEnding = true;
        if (!settings.Current.RestoreTabs)
        {
            foreach (var window in saved) session.Save(window.Id, null);
            saved = [];
        }
        if (options.App is { } app)
        {
            // The user only wants this site, but the tabs of last time must not get lost
            services.Waiting.AddRange(saved);
            BrowserWindow.OpenApp(services, app);
        }
        else foreach (var window in saved) new BrowserWindow(services, window).Show();
        if (options.App is not null)
        {
            // Its window is open
        }
        else if (saved.IsEmpty) new BrowserWindow(services, url: options.Link).Show();
        else if (options.Link is { } link) OpenLink(link);
        if (!library.IsAvailable)
            ((BrowserWindow)MainWindow).ShowNotice("Cactus can't read its saved data. Tabs, bookmarks and history from now on won't be kept.");
        _ = instance.ListenAsync(text =>
        {
            var request = StartOptions.ParseRequest(text);
            if (request.App is { } site) BrowserWindow.OpenApp(services, site);
            else OpenLink(request.Link);
        });
        _ = services.Updates.KeepUpToDateAsync(() => settings.Current.CheckForUpdates);
    }

    /// <summary>Closes Cactus, so that the installer can replace it. False if the user wants to wait.</summary>
    private bool InstallUpdate(string installer)
    {
        var windows = Windows.OfType<BrowserWindow>().ToList();
        if (windows.Any(window => window.IsPrivate || window.HasActiveDownloads) && MessageBox.Show(
                "Cactus closes for the update. Private windows and running downloads don't come back.\n\nUpdate now?", "Cactus",
                MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) return false;
        AppUpdate.Start(installer, folders);
        // Now all windows count as open, and come back
        services!.IsEnding = true;
        Shutdown();
        return true;
    }

    /// <summary>Another program opened a link, or Cactus was started again without one.</summary>
    private void OpenLink(string? link)
    {
        if (services is null) return;
        // Never in a private window, because the link would mix with what the user does there
        var restored = BrowserWindow.OpenWaiting(services);
        var window = link is null ? restored : BrowserWindow.FindNormal();
        if (window is not null && link is null)
        {
            // The windows from last time are back, which is what the user expects from a start
        }
        else if (window is null)
        {
            window = new BrowserWindow(services, url: link);
            window.Show();
        }
        else
        {
            window.OpenLink(link!);
        }
        window.Activate();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        // The last changes are still being written
        if (services is not null)
            Task.WhenAll(services.Settings.FlushAsync(), services.Session.FlushAsync(), services.Library.FlushAsync(), services.Icons.FlushAsync()).Wait(TimeSpan.FromSeconds(3));
        blocker?.Dispose();
        instance?.Dispose();
        base.OnExit(e);
    }

    private static HttpClient MakeClient()
    {
        var client = new HttpClient();
        client.DefaultRequestHeaders.UserAgent.ParseAdd("Cactus-Desktop");
        return client;
    }

    private static long HighestId(IEnumerable<SavedWindow> windows) => windows
        .SelectMany(window => window.Tabs.Tabs.Select(tab => tab.Id)
            .Concat(window.Tabs.Groups.Select(group => group.Id)).Append(window.Id))
        .DefaultIfEmpty().Max();
}
