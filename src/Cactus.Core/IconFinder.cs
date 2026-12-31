using System.Globalization;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace Cactus.Core;

/// <summary>
/// Gets the logo of a site from the site itself, for shortcuts to sites that weren't visited yet. No other service
/// learns about it, and the site gets no cookies.
/// </summary>
public sealed class IconFinder(HttpMessageHandler? handler = null)
{
    private const int GoodSize = 48;
    private const int MaxTries = 6;
    private const int MaxPage = 256 * 1024;
    private const int MaxImage = 512 * 1024;
    private const RegexOptions Options = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking;

    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(8);
    private static readonly Regex Link = new(@"<link\b[^>]*>", Options);
    private static readonly Regex Attribute = new(@"([a-z-]+)\s*=\s*(""[^""]*""|'[^']*'|[^\s""'>]+)", Options);
    private static readonly Regex Number = new(@"\d+", Options);

    private readonly HttpClient client = MakeClient(handler ?? new SocketsHttpHandler
    {
        UseCookies = false,
        AutomaticDecompression = DecompressionMethods.All
    });

    /// <summary>The file with the logo, or null when the site has no usable one.</summary>
    /// <param name="measure">The width of an image, or 0 when it can't be shown.</param>
    /// <exception cref="HttpRequestException">The site can't be reached, so it is worth another try later.</exception>
    public async Task<byte[]?> FindAsync(string page, Func<byte[], int> measure)
    {
        var (address, html) = await DownloadAsync(page, MaxPage, isPage: true).ConfigureAwait(false);
        byte[]? best = null;
        var bestWidth = 0;
        foreach (var candidate in Candidates(address, Encoding.UTF8.GetString(html)).Take(MaxTries))
        {
            try
            {
                var (_, image) = await DownloadAsync(candidate, MaxImage, isPage: false).ConfigureAwait(false);
                var width = measure(image);
                if (width > bestWidth) (best, bestWidth) = (image, width);
                if (width >= GoodSize) break;
            }
            catch (HttpRequestException)
            {
                // The next one may work
            }
        }
        return best;
    }

    /// <summary>The logos that the page names, the largest first, and then the usual places.</summary>
    public static IReadOnlyList<string> Candidates(string address, string html)
    {
        if (!Uri.TryCreate(address, UriKind.Absolute, out var page)) return [];
        var named = new List<(string Target, int Size)>();
        foreach (Match tag in Link.Matches(html))
        {
            var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (Match match in Attribute.Matches(tag.Value)) values.TryAdd(match.Groups[1].Value, match.Groups[2].Value.Trim('"', '\''));
            var kinds = values.GetValueOrDefault("rel", "").ToLowerInvariant().Split(' ');
            var isTouch = kinds.Any(kind => kind.StartsWith("apple-touch-icon", StringComparison.Ordinal));
            if (!values.TryGetValue("href", out var target) || !isTouch && !kinds.Contains("icon")) continue;
            // Windows can't read these
            if (target.Split('?')[0].EndsWith(".svg", StringComparison.OrdinalIgnoreCase) ||
                values.GetValueOrDefault("type", "").Contains("svg", StringComparison.OrdinalIgnoreCase)) continue;
            var size = Number.Match(values.GetValueOrDefault("sizes", ""));
            named.Add((WebUtility.HtmlDecode(target),
                int.TryParse(size.Value, NumberStyles.None, CultureInfo.InvariantCulture, out var known) ? known : isTouch ? 180 : 0));
        }
        return
        [
            .. named.OrderByDescending(icon => icon.Size).Select(icon => icon.Target).Append("/apple-touch-icon.png").Append("/favicon.ico")
                .Select(target => Uri.TryCreate(page, target, out var uri) ? uri : null).OfType<Uri>()
                // An encrypted page doesn't get its logo without encryption
                .Where(uri => uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp && page.Scheme == Uri.UriSchemeHttp)
                .Select(uri => uri.AbsoluteUri).Distinct()
        ];
    }

    /// <summary>The address after redirects, and the content. Of a page the first part is enough, but half an image is useless.</summary>
    private async Task<(string Address, byte[] Content)> DownloadAsync(string address, int limit, bool isPage)
    {
        using var timer = new CancellationTokenSource(Timeout);
        try
        {
            using var answer = await client.GetAsync(address, HttpCompletionOption.ResponseHeadersRead, timer.Token).ConfigureAwait(false);
            var final = answer.RequestMessage?.RequestUri?.AbsoluteUri ?? address;
            if (!answer.IsSuccessStatusCode)
            {
                // Without a page, the usual places are still worth a try
                if (isPage) return (address, []);
                throw new HttpRequestException($"HTTP {(int)answer.StatusCode}");
            }
            await using var stream = await answer.Content.ReadAsStreamAsync(timer.Token).ConfigureAwait(false);
            var content = new byte[limit];
            var length = await stream.ReadAtLeastAsync(content, limit, throwOnEndOfStream: false, timer.Token).ConfigureAwait(false);
            if (!isPage && length == limit) throw new HttpRequestException("Too large");
            return (final, content[..length]);
        }
        catch (Exception e) when (e is OperationCanceledException or IOException or InvalidDataException or InvalidOperationException or UriFormatException)
        {
            throw new HttpRequestException("The site didn't answer", e);
        }
    }

    private static HttpClient MakeClient(HttpMessageHandler handler)
    {
        var client = new HttpClient(handler);
        client.DefaultRequestHeaders.UserAgent.ParseAdd("Cactus-Desktop");
        return client;
    }
}
