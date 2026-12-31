using System.Text.Json.Serialization;

namespace Cactus.Core;

/// <summary>A site on the start page.</summary>
public sealed record Shortcut(string Title, string Url)
{
    public const int MaxTitle = 40;

    public static IReadOnlyList<Shortcut> Defaults { get; } =
    [
        new("Google", "https://www.google.com/"),
        new("YouTube", "https://www.youtube.com/"),
        new("Wikipedia", "https://www.wikipedia.org/"),
        new("Facebook", "https://www.facebook.com/")
    ];

    /// <summary>The site itself when there is no title.</summary>
    [JsonIgnore]
    public string Name => string.IsNullOrWhiteSpace(Title) ? SiteName.KeyOf(Url) ?? AddressInput.ToDisplay(Url) : Title;

    /// <summary>Only what can be opened, and nothing twice. The settings can have been edited by hand.</summary>
    public static IReadOnlyList<Shortcut> Clean(IEnumerable<Shortcut?>? shortcuts) => shortcuts is null
        ? Defaults
        : [.. shortcuts.OfType<Shortcut>().Where(shortcut => AddressInput.IsWebUrl(shortcut.Url))
            .Select(shortcut => shortcut with { Title = shortcut.Title ?? "" }).DistinctBy(shortcut => shortcut.Url)];

    /// <summary>Puts <paramref name="changed"/> in the place of <paramref name="old"/>, or at the end. An address stays only once.</summary>
    public static IReadOnlyList<Shortcut> Put(IReadOnlyList<Shortcut> all, Shortcut? old, Shortcut changed)
    {
        var place = all.FirstOrDefault(shortcut => shortcut == old) ?? all.FirstOrDefault(shortcut => shortcut.Url == changed.Url);
        return place is null
            ? [.. all, changed]
            : [.. all.Where(shortcut => shortcut == place || shortcut.Url != changed.Url).Select(shortcut => shortcut == place ? changed : shortcut)];
    }

    /// <summary>Moves a shortcut by some places. At the ends it stays where it is.</summary>
    public static IReadOnlyList<Shortcut> Move(IReadOnlyList<Shortcut> all, Shortcut moved, int by)
    {
        var rest = all.ToList();
        var from = rest.IndexOf(moved);
        if (from < 0 || from + by < 0 || from + by >= rest.Count) return all;
        rest.RemoveAt(from);
        rest.Insert(from + by, moved);
        return rest;
    }
}
