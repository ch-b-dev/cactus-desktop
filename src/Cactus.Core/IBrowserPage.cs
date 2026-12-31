namespace Cactus.Core;

public enum PageProblem
{
    /// <summary>The process that shows the page crashed or hangs. Loading the page again helps.</summary>
    PageStopped,

    /// <summary>The site can't prove who it is, so its page wasn't opened. There is no way around it.</summary>
    BadCertificate,

    /// <summary>The whole engine is gone. Only a restart of the browser helps.</summary>
    EngineStopped
}

/// <summary>A web page as the interface sees it, without anything from WebView2.</summary>
public interface IBrowserPage
{
    string Url { get; }
    string Title { get; }
    bool IsLoading { get; }

    /// <summary>False while the address is only planned, for example in a restored tab that wasn't opened yet.</summary>
    bool IsShown { get; }

    /// <summary>What went wrong, until a page loads again.</summary>
    PageProblem? Problem { get; }
    /// <summary>An error page is shown instead of the site.</summary>
    bool LoadFailed { get; }

    /// <summary>The page wants the whole screen, for example for a video.</summary>
    bool WantsFullScreen { get; }

    /// <summary>The page has an article that can be shown without everything around it.</summary>
    bool HasArticle => false;

    /// <summary>1 is the normal size.</summary>
    double Zoom { get; set; }

    bool CanGoBack { get; }
    bool CanGoForward { get; }

    /// <summary>Ads and trackers that were stopped on this page.</summary>
    int BlockedCount { get; }

    /// <summary>One or more of the properties changed.</summary>
    event EventHandler? Changed;

    event EventHandler<PageProblem>? Failed;

    /// <summary>The page tried to open a window without a click, or an ad. It comes with the address.</summary>
    event EventHandler<string>? PopupBlocked;

    /// <summary>The site wants something that the user has to decide.</summary>
    PermissionQuestion? Question { get; }

    /// <summary>The address of a page that has no encrypted version, while the user hasn't decided about it.</summary>
    string? InsecureUrl { get; }

    /// <summary><see cref="InsecureUrl"/> has a new value.</summary>
    event EventHandler? InsecureFound;

    /// <summary>Opens <see cref="InsecureUrl"/>. Its site may be used without encryption until the browser closes.</summary>
    void OpenInsecure();

    /// <summary>False if the engine refused the address.</summary>
    bool Navigate(string url);

    void GoBack();
    void GoForward();
    void Reload();
    void Stop();
}
