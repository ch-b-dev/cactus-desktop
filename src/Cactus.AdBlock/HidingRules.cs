using System.Text;
using System.Text.RegularExpressions;

namespace Cactus.AdBlock;

/// <summary>
/// Rules that hide what blocked ads leave behind, such as empty boxes. Selectors with extensions that only other
/// blockers know are left out.
/// </summary>
internal sealed partial class HidingRules
{
    private const string Hide = "{display:none!important}\n";
    private static readonly string[] OtherKinds = ["#?#", "#$#", "#%#", "#@?#", "#@$#", "##+js", "##^"];

    private readonly HashSet<string> generic;

    /// <summary>For all sites except some.</summary>
    private readonly List<(string Selector, SiteList Sites)> genericExcept;
    private readonly Dictionary<ulong, List<string>> bySite;
    private readonly Dictionary<ulong, HashSet<string>> exceptions;

    /// <summary>Nearly all pages need the same one, so it is made once.</summary>
    private readonly string genericStyle;

    private HidingRules(Builder builder)
    {
        generic = builder.Generic;
        generic.ExceptWith(builder.AllowedEverywhere);
        genericExcept = builder.GenericExcept;
        bySite = builder.BySite;
        exceptions = builder.Exceptions;
        genericStyle = MakeStyle(generic);
        Count = generic.Count + genericExcept.Count + bySite.Values.Sum(selectors => selectors.Count);
    }

    public int Count { get; }

    public static bool IsHidingRule(string line) =>
        line.Length > 3 && line[0] != '!'
        && (line.Contains("##", StringComparison.Ordinal) || line.Contains("#@#", StringComparison.Ordinal))
        && !OtherKinds.Any(mark => line.Contains(mark, StringComparison.Ordinal));

    /// <summary>A style sheet for a page on <paramref name="host"/>.</summary>
    public string StyleFor(HostName host, bool withGeneric, bool withSpecific)
    {
        var allowed = new HashSet<string>();
        var selectors = new HashSet<string>();
        foreach (var hash in host.Hashes)
        {
            if (exceptions.TryGetValue(hash, out var excepted)) allowed.UnionWith(excepted);
            if (withSpecific && bySite.TryGetValue(hash, out var specific)) selectors.UnionWith(specific);
        }
        if (withGeneric) selectors.UnionWith(genericExcept.Where(rule => rule.Sites.Matches(host)).Select(rule => rule.Selector));
        selectors.ExceptWith(allowed);
        var common = !withGeneric ? "" : allowed.Overlaps(generic) ? MakeStyle(generic.Except(allowed)) : genericStyle;
        return common + MakeStyle(selectors);
    }

    /// <summary>One selector that the engine doesn't understand spoils its whole rule, so only simple ones share a rule.</summary>
    private static string MakeStyle(IEnumerable<string> selectors)
    {
        var style = new StringBuilder();
        var parts = selectors.ToLookup(selector => Simple().IsMatch(selector));
        foreach (var some in parts[true].Chunk(500)) style.AppendJoin(',', some).Append(Hide);
        foreach (var selector in parts[false]) style.Append(selector).Append(Hide);
        return style.ToString();
    }

    [GeneratedRegex(@"^[.#][A-Za-z_][A-Za-z0-9_-]*\z")]
    private static partial Regex Simple();

    public sealed class Builder
    {
        public HashSet<string> Generic { get; } = [];
        public List<(string, SiteList)> GenericExcept { get; } = [];
        public Dictionary<ulong, List<string>> BySite { get; } = [];
        public Dictionary<ulong, HashSet<string>> Exceptions { get; } = [];
        public HashSet<string> AllowedEverywhere { get; } = [];

        public void Add(string line)
        {
            var isException = line.Contains("#@#", StringComparison.Ordinal);
            var mark = isException ? "#@#" : "##";
            var at = line.IndexOf(mark, StringComparison.Ordinal);
            var selector = line[(at + mark.Length)..].Trim();
            if (!IsUsable(selector)) return;
            var sites = line[..at].ToLowerInvariant().Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (sites.Any(site => site.AsSpan().ContainsAny('*', '/'))) return;
            var no = sites.Where(site => site[0] == '~').ToList();
            var yes = sites.Where(site => site[0] != '~').ToList();
            if (isException)
            {
                if (yes.Count == 0) AllowedEverywhere.Add(selector);
                foreach (var site in yes) Except(site);
            }
            else if (yes.Count == 0)
            {
                if (no.Count == 0) Generic.Add(selector);
                else GenericExcept.Add((selector, new SiteList(string.Join('|', no))));
            }
            else
            {
                foreach (var site in yes)
                {
                    var hash = Hosts.Hash(site);
                    if (!BySite.TryGetValue(hash, out var selectors)) BySite.Add(hash, selectors = new List<string>(1));
                    selectors.Add(selector);
                }
                foreach (var site in no) Except(site[1..]);
            }

            void Except(string site)
            {
                var hash = Hosts.Hash(site);
                if (!Exceptions.TryGetValue(hash, out var selectors)) Exceptions.Add(hash, selectors = []);
                selectors.Add(selector);
            }
        }

        public HidingRules Build() => new(this);

        // Braces or comments could turn a selector into other styles
        private static bool IsUsable(string selector) =>
            selector.Length > 0 && !selector.AsSpan().ContainsAny('{', '}')
            && !selector.Contains(":-abp-", StringComparison.Ordinal)
            && !selector.Contains(":style(", StringComparison.Ordinal)
            && !selector.Contains("/*", StringComparison.Ordinal);
    }
}
