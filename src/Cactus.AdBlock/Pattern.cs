using System.Text.RegularExpressions;

namespace Cactus.AdBlock;

internal abstract class Pattern
{
    public abstract bool Matches(Target target);
}

/// <summary>A regular expression. Most are never needed, so they are only read when they are.</summary>
internal sealed class ExpressionPattern(string source) : Pattern
{
    // A bad expression in a list must not freeze the browser
    private static readonly TimeSpan MaxTime = TimeSpan.FromMilliseconds(50);

    private Regex? regex;
    private bool unusable;

    public override bool Matches(Target target)
    {
        if (unusable) return false;
        try
        {
            regex ??= new Regex(source, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, MaxTime);
            return regex.IsMatch(target.Url);
        }
        catch (Exception e) when (e is ArgumentException or RegexMatchTimeoutException)
        {
            unusable = true;
            return false;
        }
    }
}

/// <summary>Text where * stands for anything and ^ for a separator or the end.</summary>
internal sealed class TextPattern : Pattern
{
    private enum Start
    {
        Anywhere,
        Address,
        Host
    }

    private readonly Start start;
    private readonly bool isPlain;

    /// <param name="text">In lower case.</param>
    public TextPattern(string text)
    {
        start = text.StartsWith("||", StringComparison.Ordinal) ? Start.Host : text.StartsWith('|') ? Start.Address : Start.Anywhere;
        var toEnd = text.Length > 1 && text.EndsWith('|');
        var inner = text.TrimStart('|');
        if (toEnd && inner.Length > 0) inner = inner[..^1];
        Body = inner.Trim('*');
        IsStartOpen = start == Start.Anywhere || inner.StartsWith('*');
        IsEndOpen = !toEnd || inner.EndsWith('*');
        isPlain = IsStartOpen && IsEndOpen && !Body.AsSpan().ContainsAny('*', '^');
    }

    /// <summary>Without the anchors, and without a * at either end, which would change nothing.</summary>
    public string Body { get; }

    public bool IsStartOpen { get; }
    public bool IsEndOpen { get; }

    public override bool Matches(Target target)
    {
        var url = target.Lower;
        if (Body.Length == 0) return true;
        if (isPlain) return url.Contains(Body, StringComparison.Ordinal);
        if (IsStartOpen)
        {
            for (var i = 0; i <= url.Length; i++)
            {
                if (MatchesAt(url, i)) return true;
            }
            return false;
        }
        if (start == Start.Address) return MatchesAt(url, 0);
        var host = url.IndexOf(target.Host.Text, url.IndexOf("://", StringComparison.Ordinal) + 3, StringComparison.Ordinal);
        if (host < 0) return false;
        if (MatchesAt(url, host)) return true;
        for (var i = host; i < host + target.Host.Text.Length; i++)
        {
            if (url[i] == '.' && MatchesAt(url, i + 1)) return true;
        }
        return false;
    }

    private bool MatchesAt(string url, int from)
    {
        var u = from;
        var p = 0;
        var star = -1;
        var starUrl = 0;
        while (true)
        {
            if (p == Body.Length)
            {
                if (IsEndOpen || u == url.Length) return true;
            }
            else
            {
                var c = Body[p];
                if (c == '*')
                {
                    star = ++p;
                    starUrl = u;
                    continue;
                }
                if (u < url.Length && (c == url[u] || (c == '^' && IsSeparator(url[u]))))
                {
                    p++;
                    u++;
                    continue;
                }
                if (c == '^' && u == url.Length && p == Body.Length - 1) return true;
            }
            if (star < 0 || ++starUrl > url.Length) return false;
            p = star;
            u = starUrl;
        }
    }

    private static bool IsSeparator(char c) => !(char.IsLetterOrDigit(c) || c is '_' or '-' or '.' or '%');
}
