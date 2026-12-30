namespace Cactus.AdBlock;

/// <summary>All rules of some filter lists, in the format of Adblock Plus. Reading it is safe from any thread.</summary>
public sealed class FilterSet
{
    private static readonly string[] CosmeticMarks = ["##", "#@#", "#?#", "#$#", "#%#", "#@?#", "#@$#"];
    private static readonly string[] HostsFileStarts = ["0.0.0.0 ", "127.0.0.1 "];

    private readonly HashSet<ulong> hosts;
    private readonly HashSet<ulong> thirdPartyHosts;
    private readonly RuleIndex blocking;
    private readonly RuleIndex exceptions;
    private readonly List<Rule> pageExceptions;
    private readonly HidingRules hiding;
    private readonly List<(Rule Rule, HidingParts Off)> hidingExceptions;

    private FilterSet(Builder builder)
    {
        hosts = builder.Hosts;
        thirdPartyHosts = builder.ThirdPartyHosts;
        blocking = builder.Blocking;
        exceptions = builder.Exceptions;
        pageExceptions = builder.PageExceptions;
        hiding = builder.Hiding.Build();
        hidingExceptions = builder.HidingExceptions;
    }

    public int Count => hosts.Count + thirdPartyHosts.Count + blocking.Count + exceptions.Count + pageExceptions.Count + hiding.Count;

    /// <summary>False for comments and for rules that this blocker can't use.</summary>
    public static bool IsUsed(string line) => IsNetworkRule(line) || HidingRules.IsHidingRule(line);

    /// <param name="pageUrl">The page that asks, or empty when unknown.</param>
    /// <remarks>Only for things a page loads, not for the page itself.</remarks>
    public bool Blocks(string url, string pageUrl, RequestKind kind)
    {
        if (!IsWeb(url)) return false;
        var target = new Target(url, HostName.Of(pageUrl), kind);
        var rule = blocking.Find(target);
        // Rules that only name a host are for everything a page loads
        if (rule is null && ((kind & RequestKind.All) == 0 || !BlocksHost(target))) return false;
        return rule is { IsImportant: true } || !IsExcepted(target, pageUrl);
    }

    /// <summary>For a window that the page opens.</summary>
    public bool BlocksPopup(string url, string pageUrl) => Blocks(url, pageUrl, RequestKind.Popup);

    /// <summary>A style sheet that hides the ads and empty ad spaces of a page.</summary>
    public string HidingStyle(string pageUrl)
    {
        var host = HostName.Of(pageUrl);
        if (host.Text.Length == 0) return "";
        var page = new Target(pageUrl, host, RequestKind.All);
        var off = HidingParts.None;
        foreach (var exception in hidingExceptions)
        {
            if (exception.Rule.Matches(page)) off |= exception.Off;
        }
        return hiding.StyleFor(host, !off.HasFlag(HidingParts.Generic), !off.HasFlag(HidingParts.Specific));
    }

    private static bool IsWeb(string url) => url.StartsWith("http", StringComparison.OrdinalIgnoreCase) || url.StartsWith("ws", StringComparison.OrdinalIgnoreCase);

    private bool BlocksHost(Target target)
    {
        foreach (var hash in target.Host.Hashes)
        {
            if (hosts.Contains(hash) || (target.IsThirdParty == true && thirdPartyHosts.Contains(hash))) return true;
        }
        return false;
    }

    /// <summary>Some rules switch blocking off for a whole page.</summary>
    private bool IsExcepted(Target target, string pageUrl)
    {
        if (exceptions.Find(target) is not null) return true;
        var page = new Target(pageUrl, target.Page, RequestKind.All);
        return pageExceptions.Any(rule => rule.Matches(page));
    }

    /// <summary>False for comments and for rules about the elements of a page.</summary>
    private static bool IsNetworkRule(string line) =>
        line.Length > 2 && line[0] != '!' && line[0] != '[' && line[0] != '#'
        && !CosmeticMarks.Any(mark => line.Contains(mark, StringComparison.Ordinal));

    public sealed class Builder
    {
        private readonly Dictionary<string, SiteList> siteLists = [];

        internal HashSet<ulong> Hosts { get; } = [];
        internal HashSet<ulong> ThirdPartyHosts { get; } = [];
        internal RuleIndex Blocking { get; } = new();
        internal RuleIndex Exceptions { get; } = new();
        internal List<Rule> PageExceptions { get; } = [];
        internal HidingRules.Builder Hiding { get; } = new();
        internal List<(Rule, HidingParts)> HidingExceptions { get; } = [];

        /// <summary>Adds one line of a list. Comments and rules that can't be applied here are skipped.</summary>
        public void Add(string line)
        {
            line = line.Trim();
            if (HidingRules.IsHidingRule(line))
            {
                Hiding.Add(line);
                return;
            }
            if (!IsNetworkRule(line) || AddHostsLine(line)) return;
            var isException = line.StartsWith("@@", StringComparison.Ordinal);
            var text = isException ? line[2..] : line;
            var optionsAt = FindOptions(text);
            var pattern = (optionsAt < 0 ? text : text[..optionsAt]).Trim();
            var options = optionsAt < 0
                ? new RuleOptions(RequestKind.All, Party.Any, null, false, false, HidingParts.None)
                : RuleOptions.Parse(text[(optionsAt + 1)..], siteLists);
            if (options is null) return;

            var isPlain = options is { Kinds: RequestKind.All, Sites: null, IsImportant: false } && options.Party != Party.First;
            if (!isException && isPlain && IsHostOnly(pattern))
            {
                (options.Party == Party.Third ? ThirdPartyHosts : Hosts).Add(AdBlock.Hosts.Hash(pattern[2..^1].ToLowerInvariant()));
                return;
            }
            Pattern matcher = IsExpression(pattern) ? new ExpressionPattern(pattern[1..^1]) : new TextPattern(pattern.ToLowerInvariant());
            var rule = new Rule(matcher, options.Kinds, options.Party, options.Sites, options.IsImportant);
            if (isException)
            {
                var forPage = new Rule(matcher, RequestKind.All, Party.Any, options.Sites, false);
                if (options.IsForWholePage) PageExceptions.Add(forPage);
                if (options.HidingOff != HidingParts.None) HidingExceptions.Add((forPage, options.HidingOff));
            }
            if (options.Kinds != RequestKind.None) (isException ? Exceptions : Blocking).Add(rule);
        }

        public FilterSet Build() => new(this);

        /// <summary>Some lists have the format of the hosts file of Windows.</summary>
        private bool AddHostsLine(string line)
        {
            if (!HostsFileStarts.Any(start => line.StartsWith(start, StringComparison.Ordinal))) return false;
            var comment = line.IndexOf('#');
            var names = (comment < 0 ? line : line[..comment]).Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            foreach (var name in names.Skip(1).Where(name => name.Contains('.') && name != "0.0.0.0"))
                Hosts.Add(AdBlock.Hosts.Hash(name.ToLowerInvariant()));
            return true;
        }

        private static bool IsExpression(string pattern) => pattern.Length > 2 && pattern.StartsWith('/') && pattern.EndsWith('/');

        private static int FindOptions(string text)
        {
            if (IsExpression(text)) return -1;
            var at = text.LastIndexOf('$');
            if (at < 0 || at == text.Length - 1) return -1;
            return char.IsLetterOrDigit(text[at + 1]) || text[at + 1] == '~' ? at : -1;
        }

        private static bool IsHostOnly(string pattern) =>
            pattern.Length >= 4 && pattern.StartsWith("||", StringComparison.Ordinal) && pattern.EndsWith('^')
            && pattern[2] != '.' && pattern[2] != '-'
            && pattern[2..^1].All(c => char.IsLetterOrDigit(c) || c is '.' or '-');
    }
}
