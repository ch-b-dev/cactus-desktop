namespace Cactus.AdBlock;

/// <summary>A host in lower case, with the hashes of itself and of all its parent domains.</summary>
internal sealed class HostName(string text)
{
    public static HostName None { get; } = new("");

    public string Text { get; } = text;

    /// <summary>The part of the host that one owner registers.</summary>
    public string Site { get; } = Hosts.Site(text);

    /// <summary>The shortest domain comes first, and the whole host last.</summary>
    public ulong[] Hashes { get; } = Hosts.HashSuffixes(text);

    public static HostName Of(string url) => Hosts.Of(url) is { Length: > 0 } host ? new HostName(host) : None;
}

internal static class Hosts
{
    // FNV-1a. With 64 bits, two hosts sharing a hash is practically impossible.
    private const ulong HashStart = 14695981039346656037;
    private const ulong HashPrime = 1099511628211;

    private static readonly HashSet<string> CountrySecondLevels =
        ["co", "com", "net", "org", "gov", "gob", "gouv", "edu", "ac", "or", "ne", "go", "nom", "mil", "info"];

    private static readonly HashSet<string> SharedHosts =
    [
        "github.io", "gitlab.io", "blogspot.com", "pages.dev", "workers.dev", "web.app", "firebaseapp.com",
        "netlify.app", "vercel.app", "herokuapp.com", "cloudfront.net", "azurewebsites.net"
    ];

    /// <summary>The host of a web address in lower case, or an empty text.</summary>
    public static string Of(string url)
    {
        var scheme = url.IndexOf("://", StringComparison.Ordinal);
        if (scheme < 0) return "";
        var rest = url.AsSpan(scheme + 3);
        var end = rest.IndexOfAny('/', '?', '#');
        if (end >= 0) rest = rest[..end];
        rest = rest[(rest.LastIndexOf('@') + 1)..];
        if (rest.StartsWith("["))
        {
            var close = rest.IndexOf(']');
            return close < 0 ? "" : rest[..(close + 1)].ToString().ToLowerInvariant();
        }
        var port = rest.IndexOf(':');
        if (port >= 0) rest = rest[..port];
        return rest.TrimEnd('.').ToString().ToLowerInvariant();
    }

    /// <summary>
    /// The part of a host that one owner registers, such as example.co.uk. This is a rule of thumb, because the full
    /// list of public suffixes is large. A wrong guess only affects rules about third parties.
    /// </summary>
    public static string Site(string host)
    {
        if (host.Length == 0 || host[0] == '[' || char.IsAsciiDigit(host[^1])) return host;
        var top = host.LastIndexOf('.');
        if (top <= 0) return host;
        var second = host.LastIndexOf('.', top - 1);
        if (second <= 0) return host;
        var shared = (host.Length - top - 1 == 2 && CountrySecondLevels.Contains(host[(second + 1)..top]))
            || SharedHosts.Contains(host[(second + 1)..]);
        return host[((shared ? host.LastIndexOf('.', second - 1) : second) + 1)..];
    }

    public static ulong Hash(ReadOnlySpan<char> host)
    {
        var hash = HashStart;
        for (var i = host.Length - 1; i >= 0; i--) hash = (hash ^ host[i]) * HashPrime;
        return hash;
    }

    public static ulong[] HashSuffixes(string host)
    {
        if (host.Length == 0) return [];
        var hashes = new List<ulong>(4);
        var hash = HashStart;
        for (var i = host.Length - 1; i >= 0; i--)
        {
            if (host[i] == '.') hashes.Add(hash);
            hash = (hash ^ host[i]) * HashPrime;
        }
        hashes.Add(hash);
        return [.. hashes];
    }
}
