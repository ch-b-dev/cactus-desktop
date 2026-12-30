namespace Cactus.Core;

/// <summary>The ids match the names that Cactus for Android saves, so settings can be shared later.</summary>
public sealed record SearchEngine(string Id, string Name, string HomePage, string Prefix)
{
    public static readonly SearchEngine DuckDuckGo =
        new("DUCKDUCKGO", "DuckDuckGo", "https://duckduckgo.com/", "https://duckduckgo.com/?q=");

    public static IReadOnlyList<SearchEngine> All { get; } =
    [
        DuckDuckGo,
        new("GOOGLE", "Google", "https://www.google.com/", "https://www.google.com/search?q="),
        new("BING", "Bing", "https://www.bing.com/", "https://www.bing.com/search?q="),
        new("BRAVE", "Brave Search", "https://search.brave.com/", "https://search.brave.com/search?q="),
        new("ECOSIA", "Ecosia", "https://www.ecosia.org/", "https://www.ecosia.org/search?q=")
    ];

    public static SearchEngine FromId(string? id) => All.FirstOrDefault(engine => engine.Id == id) ?? DuckDuckGo;

    public string SearchUrl(string text) => Prefix + Uri.EscapeDataString(text).Replace("%20", "+");
}
