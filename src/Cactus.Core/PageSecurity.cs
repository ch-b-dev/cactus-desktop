namespace Cactus.Core;

public enum PageSecurity
{
    /// <summary>Nothing to say: the start page, an error page or this PC itself.</summary>
    None,
    Secure,
    NotSecure
}

public static class PageSecurityCheck
{
    /// <summary>
    /// HTTPS counts as secure only when the page loaded. Cactus never lets a page with a bad certificate load.
    /// </summary>
    public static PageSecurity For(string url, bool loadFailed)
    {
        if (loadFailed || !Uri.TryCreate(url, UriKind.Absolute, out var uri)) return PageSecurity.None;
        if (uri.Scheme == Uri.UriSchemeHttps) return PageSecurity.Secure;
        return uri.Scheme == Uri.UriSchemeHttp && !uri.IsLoopback ? PageSecurity.NotSecure : PageSecurity.None;
    }
}
