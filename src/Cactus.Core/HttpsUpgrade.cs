using System.Net;

namespace Cactus.Core;

/// <summary>Finds the encrypted address for a page that would be opened without encryption.</summary>
public static class HttpsUpgrade
{
    // Names that only exist in a home or company network, where devices rarely have a certificate
    private static readonly string[] LocalEndings = [".local", ".lan", ".home", ".internal", ".intranet", ".localhost", ".test", ".home.arpa"];

    /// <summary>Null when the address is encrypted already, or when there can't be a certificate for it.</summary>
    public static string? For(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttp) return null;
        // On another port, the server doesn't speak HTTPS
        if (!uri.IsDefaultPort || uri.IsLoopback) return null;
        var host = uri.IdnHost.TrimEnd('.');
        if (uri.HostNameType is UriHostNameType.IPv4 or UriHostNameType.IPv6 || IPAddress.TryParse(host, out _)) return null;
        if (!host.Contains('.') || LocalEndings.Any(ending => host.EndsWith(ending, StringComparison.OrdinalIgnoreCase))) return null;
        return string.Concat("https", uri.AbsoluteUri.AsSpan(4));
    }

    public static string HostOf(string url) => Uri.TryCreate(url, UriKind.Absolute, out var uri) ? uri.IdnHost.ToLowerInvariant() : "";
}
