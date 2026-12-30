namespace Cactus.Core;

/// <summary>The ids match the names that Cactus for Android saves, so settings can be shared later.</summary>
/// <param name="Suggestions">Answers with a list of searches that begin like the text at its end.</param>
public sealed record SearchEngine(string Id, string Name, string HomePage, string Prefix, string Suggestions)
{
    public static readonly SearchEngine DuckDuckGo =
        new("DUCKDUCKGO", "DuckDuckGo", "https://duckduckgo.com/", "https://duckduckgo.com/?q=", "https://duckduckgo.com/ac/?type=list&q=");

    public static IReadOnlyList<SearchEngine> All { get; } =
    [
        DuckDuckGo,
        new("GOOGLE", "Google", "https://www.google.com/", "https://www.google.com/search?q=",
            "https://suggestqueries.google.com/complete/search?client=firefox&ie=utf-8&oe=utf-8&q="),
        new("BING", "Bing", "https://www.bing.com/", "https://www.bing.com/search?q=", "https://www.bing.com/osjson.aspx?query="),
        new("BRAVE", "Brave Search", "https://search.brave.com/", "https://search.brave.com/search?q=", "https://search.brave.com/api/suggest?q="),
        new("ECOSIA", "Ecosia", "https://www.ecosia.org/", "https://www.ecosia.org/search?q=", "https://ac.ecosia.org/autocomplete?type=list&q=")
    ];

    public static SearchEngine FromId(string? id) => All.FirstOrDefault(engine => engine.Id == id) ?? DuckDuckGo;

    public string SearchUrl(string text) => Prefix + Uri.EscapeDataString(text).Replace("%20", "+");
}
