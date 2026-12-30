using Cactus.Core;

namespace Cactus.Browser;

/// <summary>
/// Opens pages with encryption, even if a link says otherwise. The user can make an exception for a site, which counts
/// until the browser closes.
/// </summary>
public sealed class HttpsFirst
{
    private readonly HashSet<string> allowed = [];
    private readonly HashSet<string> allowedInPrivate = [];

    public bool IsEnabled { get; set; } = true;

    /// <summary>The address to open instead, or null to leave it as it is.</summary>
    public string? Upgrade(string url, bool isPrivate) =>
        IsEnabled && !Exceptions(isPrivate).Contains(HttpsUpgrade.HostOf(url)) ? HttpsUpgrade.For(url) : null;

    public void Allow(string url, bool isPrivate) => Exceptions(isPrivate).Add(HttpsUpgrade.HostOf(url));

    /// <summary>The last private window closed.</summary>
    public void ForgetPrivate() => allowedInPrivate.Clear();

    private HashSet<string> Exceptions(bool isPrivate) => isPrivate ? allowedInPrivate : allowed;
}
