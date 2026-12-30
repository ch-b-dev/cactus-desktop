namespace Cactus.AdBlock;

/// <summary>Kinds of hiding rules that an exception can switch off for a page.</summary>
[Flags]
internal enum HidingParts
{
    None = 0,
    Generic = 1,
    Specific = 2,
    All = Generic | Specific
}

/// <summary>The part of a rule after the $ sign.</summary>
internal sealed record RuleOptions(
    RequestKind Kinds, Party Party, SiteList? Sites, bool IsImportant, bool IsForWholePage, HidingParts HidingOff)
{
    private static readonly Dictionary<string, HidingParts> Hiding = new()
    {
        ["generichide"] = HidingParts.Generic, ["ghide"] = HidingParts.Generic, ["specifichide"] = HidingParts.Specific,
        ["elemhide"] = HidingParts.All, ["document"] = HidingParts.All, ["doc"] = HidingParts.All
    };

    private static readonly Dictionary<string, RequestKind> KindNames = new()
    {
        ["script"] = RequestKind.Script, ["image"] = RequestKind.Image, ["stylesheet"] = RequestKind.Stylesheet,
        ["css"] = RequestKind.Stylesheet, ["subdocument"] = RequestKind.Frame, ["frame"] = RequestKind.Frame,
        ["xmlhttprequest"] = RequestKind.Fetch, ["xhr"] = RequestKind.Fetch, ["media"] = RequestKind.Media,
        ["font"] = RequestKind.Font, ["websocket"] = RequestKind.WebSocket, ["ping"] = RequestKind.Ping,
        ["object"] = RequestKind.Object, ["other"] = RequestKind.Other, ["all"] = RequestKind.All, ["popup"] = RequestKind.Popup,
        // About whole pages or hidden elements, not about what a page loads
        ["document"] = RequestKind.None, ["doc"] = RequestKind.None, ["elemhide"] = RequestKind.None,
        ["generichide"] = RequestKind.None, ["ghide"] = RequestKind.None, ["specifichide"] = RequestKind.None,
        ["genericblock"] = RequestKind.None
    };

    /// <summary>Null when the rule needs something that can't be done here, such as changing headers.</summary>
    /// <param name="siteLists">Many rules share the same long list of sites.</param>
    public static RuleOptions? Parse(string text, Dictionary<string, SiteList> siteLists)
    {
        var included = RequestKind.None;
        var excluded = RequestKind.None;
        var anyIncluded = false;
        var party = Party.Any;
        SiteList? sites = null;
        var isImportant = false;
        var isForWholePage = false;
        var hidingOff = HidingParts.None;
        foreach (var part in text.ToLowerInvariant().Split(','))
        {
            var option = part.Trim();
            var no = option.StartsWith('~');
            var name = no ? option[1..] : option;
            var equals = name.IndexOf('=');
            var value = equals < 0 ? "" : name[(equals + 1)..];
            if (equals >= 0) name = name[..equals];
            if (KindNames.TryGetValue(name, out var kind))
            {
                if (no)
                {
                    excluded |= kind;
                    continue;
                }
                included |= kind;
                anyIncluded = true;
                hidingOff |= Hiding.GetValueOrDefault(name);
                if (name is "document" or "doc") isForWholePage = true;
                continue;
            }
            switch (name)
            {
                case "third-party" or "3p":
                    party = no ? Party.First : Party.Third;
                    break;
                case "first-party" or "1p":
                    party = no ? Party.Third : Party.First;
                    break;
                case "domain" or "from":
                    if (!siteLists.TryGetValue(value, out sites)) siteLists.Add(value, sites = new SiteList(value));
                    break;
                case "important":
                    isImportant = true;
                    break;
                case "redirect" or "match-case":
                    // The replacement file isn't available, so the request is only blocked
                    break;
                default:
                    return null;
            }
        }
        var kinds = (anyIncluded ? included : RequestKind.All) & ~excluded;
        if (kinds == RequestKind.None && !isForWholePage && hidingOff == HidingParts.None) return null;
        return new RuleOptions(kinds, party, sites, isImportant, isForWholePage, hidingOff);
    }
}
