namespace Cactus.Core;

public sealed record AppSettings
{
    public string SearchEngineId { get; init; } = SearchEngine.DuckDuckGo.Id;
    public string AccentColorId { get; init; } = AccentColor.Cactus.Id;
    public bool DarkTheme { get; init; } = true;

    /// <summary>The picture behind the start page.</summary>
    public string WallpaperId { get; init; } = Wallpaper.Dunes.Id;

    /// <summary>The sites on the start page.</summary>
    public IReadOnlyList<Shortcut> Shortcuts { get; init => field = Shortcut.Clean(value); } = Shortcut.Defaults;

    /// <summary>The row of bookmarks below the address.</summary>
    public bool ShowBookmarksBar { get; init; } = true;

    /// <summary>The tabs are in a list on the left, instead of a row at the top.</summary>
    public bool VerticalTabs { get; init; }

    /// <summary>That list only shows the logos.</summary>
    public bool NarrowTabs { get; init; }

    /// <summary>Holding the right button and moving the mouse goes back or forward, or to another tab.</summary>
    public bool MouseGestures { get; init; } = true;

    /// <summary>The desktop shines through the bars of the window.</summary>
    public bool GlassBars { get; init; }

    public bool RestoreTabs { get; init; } = true;
    /// <summary>Opens pages with encryption, and asks before it opens one without.</summary>
    public bool HttpsFirst { get; init; } = true;

    /// <summary>Microsoft's tracking protection also blocks things that some sites need.</summary>
    public bool StrictTracking { get; init; }

    /// <summary>Sends what the user types to the search engine, for suggestions. Never from private windows.</summary>
    public bool SuggestSearches { get; init; } = true;

    public bool CheckForUpdates { get; init; } = true;

    public bool BlockAds { get; init; } = true;

    // The file can have been edited by hand, so nothing may be missing afterwards

    /// <summary>Sites where nothing is blocked.</summary>
    public IReadOnlyList<string> AllowedSites { get; init => field = value ?? []; } = [];

    /// <summary>Addresses of filter lists that the user added.</summary>
    public IReadOnlyList<string> CustomLists { get; init => field = value ?? []; } = [];

    /// <summary>Filter rules that the user wrote, one per line.</summary>
    public string OwnRules { get; init => field = value ?? ""; } = "";

    /// <summary>Minutes until a tab that nobody looks at goes to sleep. Zero means never.</summary>
    public int SleepAfterMinutes { get; init => field = Math.Max(0, value); } = 15;

    public double WindowWidth { get; init; } = 1200;
    public double WindowHeight { get; init; } = 800;
    public bool WindowMaximized { get; init; }

    public SearchEngine GetSearchEngine() => SearchEngine.FromId(SearchEngineId);

    public AccentColor GetAccentColor() => AccentColor.FromId(AccentColorId);

    public Wallpaper GetWallpaper() => Wallpaper.FromId(WallpaperId);
}
