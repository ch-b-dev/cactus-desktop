namespace Cactus.Core;

/// <summary>Links that open another app, such as mailto. The engine asks the user before it opens one.</summary>
public static class ExternalLinks
{
    /// <summary>Parts of Windows that attackers have used through links, or that can open files. No website needs them.</summary>
    private static readonly HashSet<string> Dangerous = new(StringComparer.OrdinalIgnoreCase)
    {
        "file", "shell", "javascript", "vbscript", "data", "res", "its", "ms-its", "mk", "hcp", "ldap", "ldaps", "search", "search-ms",
        "ms-msdt", "ms-officecmd", "ms-appinstaller", "ms-cxh", "ms-cxh-full", "ms-settings", "ms-screensketch", "ms-quick-assist",
        "microsoft-edge", "ms-gamingoverlay", "ms-availablenetworks", "ms-contact-support", "windowsdefender", "telnet", "rlogin", "tn3270"
    };

    public static bool IsAllowed(string url)
    {
        var colon = url.IndexOf(':');
        return colon > 0 && !Dangerous.Contains(url[..colon].Trim());
    }
}
