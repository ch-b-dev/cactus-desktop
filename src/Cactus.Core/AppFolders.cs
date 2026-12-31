namespace Cactus.Core;

/// <summary>Where the browser keeps its data. Only this Windows user can read it.</summary>
public sealed record AppFolders(string Root)
{
    public static AppFolders Default { get; } = new(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Cactus Desktop"));

    /// <summary>Cookies, sign-ins and the cache of WebView2.</summary>
    public string WebData => Path.Combine(Root, "WebView2");

    /// <summary>Open tabs, bookmarks, history and the list of downloads.</summary>
    public string Database => Path.Combine(Root, "browser.db");

    /// <summary>Downloaded filter lists.</summary>
    public string Filters => Path.Combine(Root, "Filters");

    /// <summary>The installer of a new version, until it has run.</summary>
    public string Updates => Path.Combine(Root, "Updates");

    /// <summary>The logos of shortcuts and bookmarks.</summary>
    public string Icons => Path.Combine(Root, "Icons");

    /// <summary>The logos of sites that are on the desktop.</summary>
    public string Apps => Path.Combine(Root, "Apps");

    public string Settings => Path.Combine(Root, "settings.json");
}
