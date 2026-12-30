namespace Cactus.AdBlock;

/// <summary>
/// Finds the few rules that could match an address, so that tens of thousands don't have to be tried. Each rule is
/// stored under one word that every matching address must contain.
/// </summary>
internal sealed class RuleIndex
{
    private readonly Dictionary<int, List<Rule>> byWord = [];
    private readonly Dictionary<ulong, List<Rule>> byPage = [];
    private readonly List<Rule> others = [];

    public int Count { get; private set; }

    public void Add(Rule rule)
    {
        Count++;
        if (rule.Pattern is TextPattern text && FindBestWord(text) is { } word) Put(byWord, word, rule);
        else if (rule.Sites?.Keys is { } pages)
        {
            foreach (var page in pages) Put(byPage, page, rule);
        }
        else others.Add(rule);
    }

    /// <summary>A matching rule, preferring one that exceptions can't undo.</summary>
    public Rule? Find(Target target)
    {
        Rule? found = null;
        if (Search(others, target, ref found)) return found;
        foreach (var page in target.Page.Hashes)
        {
            if (byPage.TryGetValue(page, out var rules) && Search(rules, target, ref found)) return found;
        }
        var place = 0;
        while (NextWord(target.Lower, ref place, out var start, out var end))
        {
            if (byWord.TryGetValue(Hash(target.Lower, start, end), out var rules) && Search(rules, target, ref found)) return found;
        }
        return found;
    }

    /// <summary>True when there is no reason to look further.</summary>
    private static bool Search(List<Rule> rules, Target target, ref Rule? found)
    {
        foreach (var rule in rules)
        {
            if ((found is not null && !rule.IsImportant) || !rule.Matches(target)) continue;
            found = rule;
            if (rule.IsImportant) return true;
        }
        return false;
    }

    private int? FindBestWord(TextPattern pattern)
    {
        var text = pattern.Body;
        int? best = null;
        var bestCrowd = int.MaxValue;
        var bestLength = 0;
        var place = 0;
        while (NextWord(text, ref place, out var start, out var end))
        {
            // At an open edge or next to a *, the word in the address could be longer
            var isWhole = (start == 0 ? !pattern.IsStartOpen : text[start - 1] != '*')
                && (end == text.Length ? !pattern.IsEndOpen : text[end] != '*');
            if (!isWhole) continue;
            var word = Hash(text, start, end);
            var crowd = byWord.TryGetValue(word, out var rules) ? rules.Count : 0;
            if (crowd > bestCrowd || (crowd == bestCrowd && end - start <= bestLength)) continue;
            best = word;
            bestCrowd = crowd;
            bestLength = end - start;
        }
        return best;
    }

    /// <summary>Words have at least two letters or digits.</summary>
    private static bool NextWord(string text, ref int place, out int start, out int end)
    {
        while (place < text.Length)
        {
            while (place < text.Length && !IsInWord(text[place])) place++;
            start = place;
            while (place < text.Length && IsInWord(text[place])) place++;
            end = place;
            if (end - start >= 2) return true;
        }
        start = end = place;
        return false;
    }

    private static bool IsInWord(char c) => c is (>= 'a' and <= 'z') or (>= '0' and <= '9');

    private static int Hash(string text, int start, int end)
    {
        var hash = 0;
        for (var i = start; i < end; i++) hash = unchecked((hash * 31) + text[i]);
        return hash;
    }

    private static void Put<TKey>(Dictionary<TKey, List<Rule>> index, TKey key, Rule rule) where TKey : notnull
    {
        if (!index.TryGetValue(key, out var rules)) index.Add(key, rules = new List<Rule>(1));
        rules.Add(rule);
    }
}
