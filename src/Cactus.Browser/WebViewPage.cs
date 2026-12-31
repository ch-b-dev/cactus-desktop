using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Encodings.Web;
using System.Text.Json;
using Cactus.AdBlock;
using Cactus.Core;
using System.Windows.Media.Imaging;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;

namespace Cactus.Browser;

/// <summary>Makes a place for a page that another page opens, and returns the page inside it.</summary>
public delegate Task<WebViewPage> OpenWindow(string url, CoreWebView2WindowFeatures features);

public enum LinkTarget
{
    Tab,

    /// <summary>Next to the page with the link.</summary>
    Split,
    PrivateWindow
}

/// <summary>The user chose a link in the menu of a page.</summary>
public sealed record LinkChoice(string Url, LinkTarget Target);

/// <summary>A page in its own WebView2 control. The engine only starts when the page is needed.</summary>
public sealed class WebViewPage : IBrowserPage, IDisposable
{
    private static readonly TimeSpan MaxWaitForRules = TimeSpan.FromSeconds(5);
    private static readonly JsonSerializerOptions ScriptText = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private readonly OpenWindow openWindow;
    private static readonly TimeSpan MaxWaitForHttps = TimeSpan.FromSeconds(6);
    private static readonly TimeSpan MaxWaitForDownload = TimeSpan.FromSeconds(1);
    private readonly AdBlocker blocker;
    private readonly HttpsFirst https;
    private readonly Queue<PermissionQuestion> questions = [];
    private readonly HashSet<string> blockedFrames = [];
    private readonly bool hasOpener;
    private CoreWebView2? core;
    private Task? starting;
    private string title;
    private bool dark = true;
    private bool disposed;
    private bool hasContent;
    private bool reviewing;
    private bool isFiltering;
    private bool isCountReported = true;
    private WebViewPage? openedBy;

    // The address that was replaced by an encrypted one, and the navigation that tries it
    private string? upgradedFrom;
    private bool isUpgrading;
    private ulong? upgrade;

    // The page that is loading, and whether its certificate was refused
    private string loadingUrl = "";
    private string? cancelledUrl;
    private bool isCertificateRefused;
    private bool strictTracking;
    private string visited = "";

    /// <param name="url">The page to load at the start.</param>
    /// <param name="hasOpener">Another page opens this one and decides what it loads.</param>
    public WebViewPage(string url, string title, bool hasOpener, bool isPrivate, AdBlocker blocker, HttpsFirst https, OpenWindow openWindow)
    {
        this.https = https;
        this.blocker = blocker;
        IsPrivate = isPrivate;
        Url = url;
        this.title = title;
        this.hasOpener = hasOpener;
        this.openWindow = openWindow;
    }

    /// <summary>The control to put into the window before the start.</summary>
    public WebView2 View { get; } = new();

    public bool IsPrivate { get; }

    /// <summary>Another page opened this one, but nothing came to see. Links that only download a file do that.</summary>
    public bool IsEmptyWindow => hasOpener && !hasContent;

    public string Url { get; private set; }
    public string Title => title;
    public bool IsLoading { get; private set; }
    public bool IsShown => core is not null && core.Source == Url;
    public PageProblem? Problem { get; private set; }
    public bool LoadFailed { get; private set; }
    public bool WantsFullScreen => core?.ContainsFullScreenElement ?? false;
    public bool CanGoBack => core?.CanGoBack ?? false;
    public bool CanGoForward => core?.CanGoForward ?? false;

    public bool HasArticle { get; private set; }

    public int BlockedCount { get; private set; }
    public string? InsecureUrl { get; private set; }
    public PermissionQuestion? Question => questions.TryPeek(out var question) ? question : null;

    /// <summary>The page makes sound, or would if it wasn't muted.</summary>
    public bool IsPlayingAudio { get; private set; }

    /// <summary>Stays with the tab, also when it opens another site.</summary>
    public bool IsMuted
    {
        get;
        set
        {
            if (field == value) return;
            field = value;
            if (core is not null) core.IsMuted = value;
            RaiseChanged();
        }
    }

    /// <summary>The icon of the site as PNG.</summary>
    public byte[]? Icon { get; private set; }

    public double Zoom
    {
        get => core is null ? 1 : View.ZoomFactor;
        set
        {
            if (core is null) return;
            View.ZoomFactor = value;
            // The control only reports zooming that the user does inside the page
            RaiseChanged();
        }
    }

    public event EventHandler? Changed;

    /// <summary>The logo of the page with this address.</summary>
    public event Action<string, byte[]>? IconFound;
    public event EventHandler<PageProblem>? Failed;
    public event EventHandler<string>? PopupBlocked;
    public event EventHandler? InsecureFound;

    /// <summary>The page closed itself, as sign-in windows do when they are done.</summary>
    public event EventHandler? CloseRequested;

    /// <summary>A page was opened that belongs into the history.</summary>
    public event EventHandler? Visited;

    /// <summary>The page of the last visit has a new title.</summary>
    public event EventHandler? Retitled;

    public event EventHandler<CoreWebView2DownloadOperation>? DownloadStarted;

    /// <summary>Without a listener, the menu of the engine stays as it is.</summary>
    public event EventHandler<LinkChoice>? LinkChosen;

    /// <summary>Asked before the page opens its menu. True when the right button meant something else.</summary>
    public Func<bool>? TakesMenu { get; set; }

    /// <summary>Starts the engine for this page, once. Problems are reported by <see cref="Failed"/>.</summary>
    public Task StartAsync(BrowserEnvironment environment) => starting ??= StartOnceAsync(environment);

    private async Task StartOnceAsync(BrowserEnvironment environment)
    {
        try
        {
            await View.EnsureCoreWebView2Async(environment.Core, environment.CreatePageOptions(IsPrivate));
            // Or the first page after the start would show all its ads
            await Task.WhenAny(blocker.Ready, Task.Delay(MaxWaitForRules));
        }
        catch (Exception e) when (e is InvalidOperationException or COMException)
        {
            // A tab that was closed in the meantime ends up here too
            if (!disposed) Fail(PageProblem.EngineStopped);
            return;
        }
        if (disposed) return;
        core = View.CoreWebView2;
        BrowserEnvironment.Secure(core);
        KeepWindowOpen(View, core);
        SetStrictTracking(strictTracking);
        SetDark(dark);
        core.IsMuted = IsMuted;

        // Also without ad blocking, because of pages that must not be asked for without encryption
        core.AddWebResourceRequestedFilter("http://*", CoreWebView2WebResourceContext.Document, CoreWebView2WebResourceRequestSourceKinds.Document);
        FilterRequests();

        core.NavigationStarting += (_, e) =>
        {
            if (IsAdWindow(e.Uri))
            {
                e.Cancel = true;
                cancelledUrl = e.Uri;
                openedBy?.PopupBlocked?.Invoke(openedBy, e.Uri);
                CloseRequested?.Invoke(this, EventArgs.Empty);
                return;
            }
            if (UseHttps(e)) return;
            loadingUrl = e.Uri;
            cancelledUrl = null;
            isCertificateRefused = false;
            FilterRequests();
            blockedFrames.Clear();
            if (e.NavigationId != upgrade) InsecureUrl = null;
            // The page that asked goes away
            DropQuestions();
            LoadFailed = false;
            Problem = null;
            HasArticle = false;
            SetLoading(true);
        };
        core.ContentLoading += (_, e) =>
        {
            if (e.NavigationId == upgrade && !e.IsErrorPage)
            {
                EndUpgrade();
                InsecureUrl = null;
            }
            BlockedCount = 0;
            // Pages without colors of their own count on white, or their black text can't be read
            if (core is null || !AddressInput.IsWebUrl(core.Source)) return;
            hasContent = true;
            View.DefaultBackgroundColor = System.Drawing.Color.White;
            if (!e.IsErrorPage) HideAds();
        };
        core.NavigationCompleted += (_, e) =>
        {
            // Stopping a page or starting a download isn't a failure
            LoadFailed = !e.IsSuccess && e.WebErrorStatus is not
                (CoreWebView2WebErrorStatus.OperationCanceled or CoreWebView2WebErrorStatus.ConnectionAborted);
            SetLoading(false);
            if (e.IsSuccess) Visit();
            if (e.IsSuccess) LookForArticle(TimeSpan.Zero);
            var isRefused = isCertificateRefused && !e.IsSuccess;
            if (e.NavigationId == upgrade)
            {
                // With a status, the server did answer with encryption
                if (isRefused || (LoadFailed && e.HttpStatusCode == 0)) OfferInsecure();
                if (!isRefused && e.WebErrorStatus == CoreWebView2WebErrorStatus.ConnectionAborted) OfferUnlessDownload(e.NavigationId);
                else EndUpgrade();
            }
            else if (isRefused)
            {
                Fail(PageProblem.BadCertificate);
            }
            isCertificateRefused = false;
        };
        core.SourceChanged += (_, e) =>
        {
            Url = core?.Source ?? Url;
            RaiseChanged();
            // Sites such as YouTube change the address without loading a new page
            if (!e.IsNewDocument)
            {
                Visit();
                LookForArticle(TimeSpan.FromSeconds(1));
            }
        };
        core.HistoryChanged += (_, _) => RaiseChanged();
        core.DocumentTitleChanged += (_, _) =>
        {
            title = core?.DocumentTitle ?? title;
            RaiseChanged();
            if (core?.Source == visited) Retitled?.Invoke(this, EventArgs.Empty);
        };
        core.ContainsFullScreenElementChanged += (_, _) => RaiseChanged();
        core.IsDocumentPlayingAudioChanged += (_, _) =>
        {
            IsPlayingAudio = core?.IsDocumentPlayingAudio ?? false;
            RaiseChanged();
        };
        core.FaviconChanged += OnFaviconChanged;
        View.ZoomFactorChanged += (_, _) => RaiseChanged();
        core.WindowCloseRequested += (_, _) => CloseRequested?.Invoke(this, EventArgs.Empty);
        core.NewWindowRequested += OnNewWindowRequested;
        core.WebResourceRequested += (_, e) => Filter(e, environment.Core);
        core.FrameNavigationStarting += (_, e) =>
        {
            if (!blocker.Blocks(e.Uri, Url, RequestKind.Frame, IsPrivate)) return;
            // This keeps the frame empty, but its request is already on the way and has to be stopped too
            e.Cancel = true;
            blockedFrames.Add(e.Uri);
            CountBlocked();
        };
        core.ContextMenuRequested += (_, e) => ChangeMenu(e, environment.Core);
        core.IsDefaultDownloadDialogOpenChanged += (_, _) =>
        {
            if (core is not { IsDefaultDownloadDialogOpen: true }) return;
            // Cactus has its own list, so this window only shows when it was asked for
            if (!reviewing) core.CloseDefaultDownloadDialog();
            reviewing = false;
        };
        core.DownloadStarting += (_, e) =>
        {
            EndUpgrade();
            // Not marked as handled, or the engine would leave the file out of its own window. That is the only place
            // where the user can decide about files that SmartScreen holds back.
            DownloadStarted?.Invoke(this, e.DownloadOperation);
        };
        core.ServerCertificateErrorDetected += (_, e) =>
        {
            // Refused by BrowserEnvironment.Secure. For pictures and scripts of a page, that needs no message.
            if (HttpsUpgrade.HostOf(e.RequestUri) == HttpsUpgrade.HostOf(loadingUrl) && IsLoading) isCertificateRefused = true;
        };
        core.PermissionRequested += OnPermissionRequested;
        core.LaunchingExternalUriScheme += (_, e) => e.Cancel = !ExternalLinks.IsAllowed(e.Uri);
        core.ProcessFailed += OnProcessFailed;

        if (!hasOpener) core.Navigate(Url);
    }

    public void Dispose()
    {
        disposed = true;
        DropQuestions();
        core = null;
        View.Dispose();
    }

    /// <summary>
    /// Stops the scripts of a hidden page and lets Windows use its memory. Showing the page wakes it up. Returns false if
    /// the page is busy with something that the user would miss.
    /// </summary>
    public async Task<bool> SleepAsync()
    {
        try
        {
            if (core is null || core.IsSuspended) return core is not null;
            if (IsLoading || Question is not null || core.IsDocumentPlayingAudio || await MayReportAsync(core)) return false;
            // The tab can have been opened or closed while waiting
            if (core is null || View.IsVisible || !await core.TrySuspendAsync()) return false;
            if (core is not null && !View.IsVisible) core.MemoryUsageTargetLevel = CoreWebView2MemoryUsageTargetLevel.Low;
            return true;
        }
        catch (Exception e) when (e is COMException or InvalidOperationException)
        {
            // It was shown or closed at the same moment
            return false;
        }
    }

    /// <summary>Call this before the page is shown. The engine continues its scripts by itself.</summary>
    public void Wake()
    {
        if (core is not null) core.MemoryUsageTargetLevel = CoreWebView2MemoryUsageTargetLevel.Normal;
    }

    public bool IsAsleep => core?.IsSuspended ?? false;

    /// <summary>Sites that may show notifications or use the camera, such as mail and calls, have to go on.</summary>
    private static async Task<bool> MayReportAsync(CoreWebView2 core)
    {
        var host = HttpsUpgrade.HostOf(core.Source);
        return (await core.Profile.GetNonDefaultPermissionSettingsAsync()).Any(setting =>
            setting.PermissionState == CoreWebView2PermissionState.Allow
            && PermissionKinds.ToPermission(setting.PermissionKind) is SitePermission.Notifications or SitePermission.Camera or SitePermission.Microphone
            && HttpsUpgrade.HostOf(setting.PermissionOrigin) == host);
    }

    /// <summary>Ends the page but keeps its engine, because its downloads would end too.</summary>
    public void Empty() => core?.Navigate("about:blank");

    /// <summary>Opens the window of the engine where the user decides about files that SmartScreen holds back.</summary>
    public void ReviewDownloads()
    {
        if (core is null || core.IsDefaultDownloadDialogOpen) return;
        reviewing = true;
        core.OpenDefaultDownloadDialog();
    }

    /// <summary>The engine keeps a list of its own, for example to give visited links another color.</summary>
    public async Task ClearHistoryAsync(DateTime since)
    {
        if (core is null) return;
        await core.Profile.ClearBrowsingDataAsync(
            CoreWebView2BrowsingDataKinds.BrowsingHistory | CoreWebView2BrowsingDataKinds.DownloadHistory, since, DateTime.Now);
    }

    /// <summary>Tells sites which theme to use, and avoids a white flash before the first page.</summary>
    public void SetDark(bool value)
    {
        dark = value;
        if (!IsShown) View.DefaultBackgroundColor = value ? System.Drawing.Color.FromArgb(15, 15, 15) : System.Drawing.Color.White;
        if (core is null) return;
        core.Profile.PreferredColorScheme =
            value ? CoreWebView2PreferredColorScheme.Dark : CoreWebView2PreferredColorScheme.Light;
    }

    /// <summary>How much Microsoft's tracking protection blocks, in addition to the filter lists.</summary>
    public void SetStrictTracking(bool value)
    {
        strictTracking = value;
        if (core is null) return;
        core.Profile.PreferredTrackingPreventionLevel =
            value ? CoreWebView2TrackingPreventionLevel.Strict : CoreWebView2TrackingPreventionLevel.Balanced;
    }

    public void OpenInsecure()
    {
        if (InsecureUrl is not { } url) return;
        https.Allow(url, IsPrivate);
        EndUpgrade();
        InsecureUrl = null;
        Navigate(url);
    }

    /// <summary>An address that comes before the engine is ready opens as soon as it is.</summary>
    public bool Navigate(string url)
    {
        // What was tried before doesn't matter any more
        EndUpgrade();
        if (Problem == PageProblem.EngineStopped || !(AddressInput.IsWebUrl(url) || url == StartPage.Url)) return false;
        if (core is null)
        {
            Url = url;
            RaiseChanged();
            return true;
        }
        try
        {
            core.Navigate(url);
        }
        catch (ArgumentException)
        {
            return false;
        }
        if (url == StartPage.Url)
        {
            // The app draws this page, so it doesn't have to wait for the engine
            Url = url;
            RaiseChanged();
        }
        return true;
    }

    public void GoBack() => core?.GoBack();
    public void GoForward() => core?.GoForward();
    public void Reload() => core?.Reload();
    public void Stop()
    {
        EndUpgrade();
        core?.Stop();
    }

    /// <summary>
    /// The control closes the whole window when a page closes itself, with all other tabs in it. It has no setting
    /// for that, so its private handler is taken away. A test notices if a new version of WebView2 changes this.
    /// </summary>
    private static void KeepWindowOpen(WebView2 view, CoreWebView2 core)
    {
        const BindingFlags hidden = BindingFlags.Instance | BindingFlags.NonPublic;
        var inner = view.GetType().GetField("m_webview2Base", hidden)?.GetValue(view);
        var handler = inner?.GetType().GetMethod("CoreWebView2_WindowCloseRequested", hidden);
        if (handler is not null) core.WindowCloseRequested -= handler.CreateDelegate<EventHandler<object>>(inner);
    }

    /// <summary>
    /// The new page is connected to the one that opened it. "Sign in with Google" on other sites needs that to
    /// report back.
    /// </summary>
    private async void OnNewWindowRequested(object? sender, CoreWebView2NewWindowRequestedEventArgs e)
    {
        e.Handled = true;
        if (!e.IsUserInitiated || blocker.BlocksPopup(e.Uri, Url, IsPrivate))
        {
            PopupBlocked?.Invoke(this, e.Uri);
            return;
        }
        using var deferral = e.GetDeferral();
        // Without an engine, because it was closed again already, there is nothing to connect
        var page = await openWindow(e.Uri, e.WindowFeatures);
        page.openedBy = this;
        if (page.core is { } opened) e.NewWindow = opened;
    }

    private async void OnFaviconChanged(object? sender, object e)
    {
        try
        {
            if (core is null) return;
            // The next page may be here before its logo
            var address = core.Source;
            byte[]? icon = null;
            if (core.FaviconUri.Length > 0)
            {
                await using var png = await core.GetFaviconAsync(CoreWebView2FaviconImageFormat.Png);
                using var copy = new MemoryStream();
                await png.CopyToAsync(copy);
                if (copy.Length > 0) icon = copy.ToArray();
            }
            Icon = icon;
            RaiseChanged();
            if (icon is not null) IconFound?.Invoke(address, icon);
        }
        catch (Exception error) when (error is COMException or InvalidOperationException)
        {
            // The tab was closed, or the site has no usable icon
        }
    }

    private void OnProcessFailed(object? sender, CoreWebView2ProcessFailedEventArgs e)
    {
        switch (e.ProcessFailedKind)
        {
            case CoreWebView2ProcessFailedKind.BrowserProcessExited:
                // Nothing can be asked from the engine any more
                core = null;
                Fail(PageProblem.EngineStopped);
                break;
            case CoreWebView2ProcessFailedKind.RenderProcessExited:
            case CoreWebView2ProcessFailedKind.RenderProcessUnresponsive:
                Fail(PageProblem.PageStopped);
                break;
            // WebView2 restarts its other processes by itself
        }
    }

    /// <summary>True if an encrypted page is opened instead of this one.</summary>
    private bool UseHttps(CoreWebView2NavigationStartingEventArgs e)
    {
        // What a form sends would be lost
        if (e.RequestHeaders.Contains("Content-Type") || https.Upgrade(e.Uri, IsPrivate) is not { } better)
        {
            if (isUpgrading && upgradedFrom is not null && HttpsUpgrade.HostOf(e.Uri) != HttpsUpgrade.HostOf(upgradedFrom))
            {
                // The engine tries an earlier page again, just before the encrypted one opens
                e.Cancel = true;
                return true;
            }
            if (isUpgrading) WatchUpgrade(e.NavigationId);
            // A redirect belongs to the same attempt
            else if (!e.IsRedirected)
            {
                var tried = InsecureUrl ?? upgradedFrom;
                EndUpgrade();
                if (tried is null || HttpsUpgrade.For(tried) != e.Uri) return false;
                // The engine tries a failed page again by itself. That doesn't take the offer away.
                upgradedFrom = tried;
                upgrade = e.NavigationId;
                OfferInsecure();
            }
            return false;
        }
        e.Cancel = true;
        cancelledUrl = e.Uri;
        InsecureUrl = null;
        SetLoading(false);
        if (e.IsRedirected && upgradedFrom is not null && HttpsUpgrade.HostOf(upgradedFrom) == HttpsUpgrade.HostOf(e.Uri))
        {
            // The encrypted page sends everybody back to the one without
            upgradedFrom = e.Uri;
            OfferInsecure();
            EndUpgrade();
            return true;
        }
        upgradedFrom = e.Uri;
        upgrade = null;
        isUpgrading = true;
        var from = e.Uri;
        // Not inside the event of the page that it cancels
        View.Dispatcher.BeginInvoke(() =>
        {
            if (upgradedFrom == from) core?.Navigate(better);
        });
        return true;
    }

    /// <summary>Some servers never answer on the other port. The user shouldn't have to wait until the engine gives up.</summary>
    private async void WatchUpgrade(ulong navigation)
    {
        isUpgrading = false;
        upgrade = navigation;
        await Task.Delay(MaxWaitForHttps);
        if (upgrade == navigation && !disposed) OfferInsecure();
    }

    /// <summary>A server that hangs up and a download end a page in the same way. The download is only reported afterwards.</summary>
    private async void OfferUnlessDownload(ulong navigation)
    {
        await Task.Delay(MaxWaitForDownload);
        if (upgrade != navigation || disposed) return;
        OfferInsecure();
        EndUpgrade();
    }

    private void OfferInsecure()
    {
        // Already offered, and only tried again
        if (InsecureUrl == upgradedFrom) return;
        InsecureUrl = upgradedFrom;
        InsecureFound?.Invoke(this, EventArgs.Empty);
    }

    private void EndUpgrade()
    {
        isUpgrading = false;
        upgradedFrom = null;
        upgrade = null;
    }

    private void OnPermissionRequested(object? sender, CoreWebView2PermissionRequestedEventArgs e)
    {
        if (PermissionKinds.ToPermission(e.PermissionKind) is not { } permission) return;
        e.Handled = true;
        var deferral = e.GetDeferral();
        questions.Enqueue(new PermissionQuestion(e.Uri, permission, allow =>
        {
            try
            {
                e.State = allow == true ? CoreWebView2PermissionState.Allow : CoreWebView2PermissionState.Deny;
                e.SavesInProfile = allow is not null;
                deferral.Complete();
            }
            catch (Exception error) when (error is COMException or InvalidOperationException)
            {
                // The page is gone, so nobody waits for the answer
            }
            if (questions.Count > 0) questions.Dequeue();
            if (!disposed) RaiseChanged();
        }));
        RaiseChanged();
    }

    private void DropQuestions()
    {
        while (Question is { } question) question.Answer(null);
    }

    /// <summary>Many ads open an empty window first and only then say what it shows.</summary>
    private bool IsAdWindow(string url) =>
        openedBy is not null && !hasContent && blocker.BlocksPopup(url, openedBy.Url, IsPrivate);

    /// <summary>Without blocking, the engine doesn't have to ask about each request.</summary>
    private void FilterRequests()
    {
        if (core is null || isFiltering == blocker.IsEnabled) return;
        isFiltering = blocker.IsEnabled;
        if (isFiltering) core.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All, CoreWebView2WebResourceRequestSourceKinds.All);
        else core.RemoveWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All, CoreWebView2WebResourceRequestSourceKinds.All);
    }

    private void Filter(CoreWebView2WebResourceRequestedEventArgs e, CoreWebView2Environment environment)
    {
        var url = e.Request.Uri;
        if (e.ResourceContext == CoreWebView2WebResourceContext.Document)
        {
            // Cancelling a page or a frame can come too late for its request, so these are stopped here too
            if (!blockedFrames.Contains(url) && url != cancelledUrl) return;
        }
        else
        {
            if (!blocker.Blocks(url, Url, KindOf(e.ResourceContext), IsPrivate)) return;
            CountBlocked();
        }
        e.Response = environment.CreateWebResourceResponse(null, 403, "Blocked by Cactus", "");
    }

    private static RequestKind KindOf(CoreWebView2WebResourceContext context) => context switch
    {
        CoreWebView2WebResourceContext.Script => RequestKind.Script,
        CoreWebView2WebResourceContext.Image => RequestKind.Image,
        CoreWebView2WebResourceContext.Stylesheet => RequestKind.Stylesheet,
        CoreWebView2WebResourceContext.Font => RequestKind.Font,
        CoreWebView2WebResourceContext.Media or CoreWebView2WebResourceContext.TextTrack => RequestKind.Media,
        CoreWebView2WebResourceContext.XmlHttpRequest or CoreWebView2WebResourceContext.Fetch
            or CoreWebView2WebResourceContext.EventSource => RequestKind.Fetch,
        CoreWebView2WebResourceContext.Websocket => RequestKind.WebSocket,
        CoreWebView2WebResourceContext.Ping or CoreWebView2WebResourceContext.CspViolationReport => RequestKind.Ping,
        _ => RequestKind.Other
    };

    /// <summary>Pages can have hundreds of ads, so the interface only hears about several at once.</summary>
    private void CountBlocked()
    {
        BlockedCount++;
        if (!isCountReported) return;
        isCountReported = false;
        View.Dispatcher.BeginInvoke(() =>
        {
            isCountReported = true;
            RaiseChanged();
        }, System.Windows.Threading.DispatcherPriority.Background);
    }

    /// <summary>
    /// Hides the empty spaces that blocked ads leave. The style is only given to the page. Nothing comes back from it.
    /// Made this way, it also works on sites that forbid other styles.
    /// </summary>
    private async void HideAds()
    {
        if (core is null || blocker.HidingStyle(core.Source, IsPrivate) is not { Length: > 0 } style) return;
        try
        {
            await core.ExecuteScriptAsync(
                "(() => { const style = new CSSStyleSheet(); style.replaceSync(" + JsonSerializer.Serialize(style, ScriptText)
                + "); document.adoptedStyleSheets = [...document.adoptedStyleSheets, style]; })()");
        }
        catch (Exception e) when (e is COMException or InvalidOperationException)
        {
            // The page is gone already
        }
    }

    /// <summary>Shows only the article, or the whole page again. False when there is no article.</summary>
    public async Task<bool> ToggleReaderAsync(ReaderColors colors) =>
        core is not null && AddressInput.IsWebUrl(core.Source) && await Reader.ToggleAsync(core, colors);

    /// <summary>Moves the video of the page into a small window above all others, or back. False when there is none.</summary>
    public async Task<bool> ToggleFloatingVideoAsync() => core is not null && await FloatingVideo.ToggleAsync(core);

    /// <summary>A picture of what the user sees now, or null.</summary>
    public async Task<BitmapSource?> TakeVisibleAsync() => core is null ? null : await Screenshot.TakeVisibleAsync(core);

    /// <summary>A picture of the whole page, or null.</summary>
    public async Task<PagePicture?> TakeAllAsync() => core is null ? null : await Screenshot.TakeAllAsync(core);

    /// <param name="wait">For pages that load their content after they changed the address.</param>
    private async void LookForArticle(TimeSpan wait)
    {
        await Task.Delay(wait);
        if (disposed || core is null || core.IsSuspended || !AddressInput.IsWebUrl(core.Source)) return;
        var url = core.Source;
        var found = await Reader.FindsArticleAsync(core);
        if (disposed || core.Source != url || HasArticle == found) return;
        HasArticle = found;
        RaiseChanged();
    }

    private void Visit()
    {
        // Loading a page again isn't another visit
        if (core is null || core.Source == visited || !AddressInput.IsWebUrl(core.Source)) return;
        visited = core.Source;
        Visited?.Invoke(this, EventArgs.Empty);
    }

    private void ChangeMenu(CoreWebView2ContextMenuRequestedEventArgs e, CoreWebView2Environment environment)
    {
        if (TakesMenu?.Invoke() == true)
        {
            e.Handled = true;
            return;
        }
        if (LinkChosen is null || !e.ContextMenuTarget.HasLinkUri || !AddressInput.IsWebUrl(e.ContextMenuTarget.LinkUri)) return;
        var link = e.ContextMenuTarget.LinkUri;
        var items = e.MenuItems;
        var place = 0;
        for (var i = items.Count - 1; i >= 0; i--)
        {
            if (items[i].Name != "openLinkInNewWindow") continue;
            items.RemoveAt(i);
            place = i;
        }
        if (!IsPrivate) Add("Open link in private window", LinkTarget.PrivateWindow);
        Add("Open link in split view", LinkTarget.Split);
        Add("Open link in new tab", LinkTarget.Tab);

        void Add(string label, LinkTarget target)
        {
            var item = environment.CreateContextMenuItem(label, null, CoreWebView2ContextMenuItemKind.Command);
            item.CustomItemSelected += (_, _) => LinkChosen?.Invoke(this, new LinkChoice(link, target));
            items.Insert(place, item);
        }
    }

    private void Fail(PageProblem problem)
    {
        Problem = problem;
        SetLoading(false);
        Failed?.Invoke(this, problem);
    }

    private void SetLoading(bool loading)
    {
        IsLoading = loading;
        RaiseChanged();
    }

    private void RaiseChanged() => Changed?.Invoke(this, EventArgs.Empty);
}
