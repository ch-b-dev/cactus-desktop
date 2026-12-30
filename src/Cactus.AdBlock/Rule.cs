namespace Cactus.AdBlock;

internal enum Party
{
    Any,
    First,
    Third
}

/// <summary>The sites a rule is for, written like "news.com|~sport.news.com|google.*".</summary>
internal sealed class SiteList
{
    private readonly ulong[] included;
    private readonly ulong[] excluded;

    /// <summary>Entries such as "google.*", without the ending ".*".</summary>
    private readonly string[] anyEnding;

    public SiteList(string text)
    {
        var parts = text.Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var yes = parts.Where(part => part[0] != '~').ToList();
        included = Sorted(yes.Where(part => !part.EndsWith(".*", StringComparison.Ordinal)));
        excluded = Sorted(parts.Where(part => part[0] == '~').Select(part => part[1..]));
        anyEnding = [.. yes.Where(part => part.EndsWith(".*", StringComparison.Ordinal)).Select(part => part[..^2])];
    }

    /// <summary>Hashes to find a rule by, or null when it isn't limited to known sites.</summary>
    public ulong[]? Keys => included.Length > 0 && anyEnding.Length == 0 ? included : null;

    public bool Matches(HostName page)
    {
        var allowed = included.Length == 0 && anyEnding.Length == 0;
        if (anyEnding.Length > 0)
        {
            var dot = page.Site.IndexOf('.');
            var name = page.Text[..^page.Site.Length] + (dot < 0 ? page.Site : page.Site[..dot]);
            foreach (var entry in anyEnding)
            {
                if (name == entry || name.EndsWith("." + entry, StringComparison.Ordinal)) allowed = true;
            }
        }
        // The longest matching domain decides, and it comes last
        foreach (var hash in page.Hashes)
        {
            if (Array.BinarySearch(included, hash) >= 0) allowed = true;
            if (Array.BinarySearch(excluded, hash) >= 0) allowed = false;
        }
        return allowed;
    }

    private static ulong[] Sorted(IEnumerable<string> hosts) => [.. hosts.Select(host => Hosts.Hash(host)).Order()];
}

/// <summary>What a rule needs to know about a request.</summary>
internal sealed class Target(string url, HostName page, RequestKind kind)
{
    public string Url { get; } = url;
    public string Lower { get; } = url.ToLowerInvariant();
    public HostName Host { get; } = HostName.Of(url);
    public HostName Page { get; } = page;
    public RequestKind Kind { get; } = kind;

    /// <summary>Null when the page isn't known.</summary>
    public bool? IsThirdParty => Page.Text.Length == 0 ? null : Host.Site != Page.Site;
}

/// <summary>One rule with a pattern. Rules that only name a host are kept as hashes by <see cref="FilterSet"/>.</summary>
internal sealed record Rule(Pattern Pattern, RequestKind Kinds, Party Party, SiteList? Sites, bool IsImportant)
{
    public bool Matches(Target target) =>
        (Kinds & target.Kind) != 0
        && (Party == Party.Any || target.IsThirdParty == (Party == Party.Third))
        && (Sites is null || Sites.Matches(target.Page))
        && Pattern.Matches(target);
}
