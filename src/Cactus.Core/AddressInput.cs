using System.Text.RegularExpressions;

namespace Cactus.Core;

/// <summary>Decides what typed text means. The rules are the same as in Cactus for Android.</summary>
public static class AddressInput
{
    // This engine runs in linear time, so no typed or pasted text can make it hang
    private const RegexOptions Options =
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.NonBacktracking;

    private const string End = @"(:\d{1,5})?([/?#]\S*)?\z";
    private const string Label = @"[\p{L}\p{N}]([\p{L}\p{N}_-]*[\p{L}\p{N}])?";
    private const string Octet = @"(25[0-5]|2[0-4]\d|1?\d?\d)";

    private static readonly Regex WebUrl = new(@"^https?://[^\s/?#]\S*\z", Options);
    private static readonly Regex Domain = new($@"^({Label}\.)+(\p{{L}}{{2,}}|xn--[a-z0-9-]+)\.?{End}", Options);
    private static readonly Regex Local = new($@"^(localhost|{Octet}(\.{Octet}){{3}}|\[[0-9a-f:.]+\]){End}", Options);

    /// <summary>The page for what was typed: an address, or a search. Null when empty.</summary>
    public static string? ToUrl(string typed, SearchEngine engine)
    {
        var text = typed.Trim();
        return text.Length == 0 ? null : ToAddress(text) ?? engine.SearchUrl(text);
    }

    /// <summary>The page for a typed address. Null when it is something else.</summary>
    public static string? ToAddress(string typed)
    {
        var text = typed.Trim();
        if (WebUrl.IsMatch(text)) return text;
        if (Domain.IsMatch(text)) return "https://" + text;
        // Devices on the local network rarely have a certificate
        if (Local.IsMatch(text)) return "http://" + text;
        return null;
    }

    /// <summary>A shorter form for the address bar. Plain HTTP stays visible, because it isn't secure.</summary>
    public static string ToDisplay(string url)
    {
        const string https = "https://";
        if (!url.StartsWith(https, StringComparison.OrdinalIgnoreCase)) return url;
        var text = url[https.Length..];
        return text.IndexOf('/') == text.Length - 1 ? text.TrimEnd('/') : text;
    }

    public static bool IsWebUrl(string? url) =>
        url is not null &&
        (url.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ||
         url.StartsWith("http://", StringComparison.OrdinalIgnoreCase));
}
