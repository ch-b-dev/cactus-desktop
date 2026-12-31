using System.Text.RegularExpressions;

namespace Cactus.Core;

/// <summary>What the pages of one site have in common.</summary>
public static class SiteName
{
    private const RegexOptions Options = RegexOptions.CultureInvariant | RegexOptions.NonBacktracking;
    private static readonly Regex Prefix = new(@"^(www|m|mobile)\.(.+\..+)\z", Options);
    private static readonly Regex Allowed = new(@"^[a-z0-9_-][a-z0-9._-]{0,119}\z", Options);

    /// <summary>
    /// The host without "www". The mobile and the normal version of a site share a logo. Null when it can't be a part
    /// of a file name.
    /// </summary>
    public static string? KeyOf(string url)
    {
        if (!AddressInput.IsWebUrl(url) || !Uri.TryCreate(url, UriKind.Absolute, out var uri)) return null;
        var host = uri.IdnHost.ToLowerInvariant();
        var key = Prefix.Match(host) is { Success: true } match ? match.Groups[2].Value : host;
        return Allowed.IsMatch(key) ? key : null;
    }
}
