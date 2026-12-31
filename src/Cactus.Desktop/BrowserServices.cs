using Cactus.AdBlock;
using Cactus.Browser;
using Cactus.Core;
using Cactus.Core.Library;
using Cactus.Core.Storage;
using Cactus.Core.Tabs;
using Cactus.Core.Updates;

namespace Cactus.Desktop;

/// <summary>What all windows share.</summary>
public sealed record BrowserServices(
    BrowserEnvironment Environment, SettingsService Settings, SessionService Session, LibraryService Library,
    DownloadService Downloads, AdBlocker Blocker, HttpsFirst Https, IdSource Ids,
    SearchSuggestions Suggestions, UpdateService Updates, SiteIcons Icons)
{
    /// <summary>Null in tests, which must not write into the folder of the user.</summary>
    public AppFolders? Folders { get; init; }

    /// <summary>
    /// Saved windows that aren't open, because only sites from the desktop are. They come back when the user wants a
    /// normal window.
    /// </summary>
    public List<SavedWindow> Waiting { get; } = [];

    /// <summary>Windows is shutting down and closes the windows, so all of them must come back later.</summary>
    public bool IsEnding { get; set; }

    /// <summary>
    /// The saved tabs of the last normal window, when it closed while private windows stayed open. They come back
    /// at the next start, unless another normal window takes over.
    /// </summary>
    public long? ClosedWindow { get; set; }
}
