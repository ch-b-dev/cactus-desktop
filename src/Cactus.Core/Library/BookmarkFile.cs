using System.Globalization;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace Cactus.Core.Library;

/// <summary>The HTML file that browsers, Cactus for Android among them, use to exchange bookmarks.</summary>
public static partial class BookmarkFile
{
    public const long MaxBytes = 30 * 1024 * 1024;
    private const int MaxDepth = 50;

    /// <summary>Adds what the file has and <paramref name="state"/> doesn't. Null when it isn't a bookmarks file.</summary>
    public static (BookmarkState State, int Added)? Import(BookmarkState state, string html, long now)
    {
        if (!html.AsSpan(0, Math.Min(html.Length, 1000)).Contains("NETSCAPE-Bookmark-file", StringComparison.OrdinalIgnoreCase)) return null;
        var added = 0;
        // Null is a list without a folder of its own, such as the outermost one
        var open = new Stack<string?>();
        string? heading = null;
        foreach (Match part in Part().Matches(html))
        {
            if (part.Groups["folder"].Success)
            {
                heading = ToText(part.Groups["folder"].Value);
            }
            else if (part.Groups["open"].Success)
            {
                open.Push(open.Count < MaxDepth ? heading : null);
                heading = null;
            }
            else if (part.Groups["close"].Success)
            {
                open.TryPop(out _);
            }
            else
            {
                var attributes = part.Groups["attributes"].Value;
                var url = WebUtility.HtmlDecode(Address().Match(attributes).Groups[1].Value).Trim();
                if (!AddressInput.IsWebUrl(url) || state.Find(url) is not null) continue;
                var time = long.TryParse(Date().Match(attributes).Groups[1].Value, CultureInfo.InvariantCulture, out var seconds) ? seconds * 1000 : now;
                // Folders are made when something is in them, and used again when they exist
                long? folder = null;
                foreach (var name in open.Reverse())
                {
                    if (string.IsNullOrWhiteSpace(name)) continue;
                    if (state.FoldersIn(folder).FirstOrDefault(known => known.Name == name) is { } found)
                    {
                        folder = found.Id;
                    }
                    else
                    {
                        state = state.AddFolder(name, folder, out var made);
                        folder = made.Id;
                    }
                }
                state = state.Put(new Bookmark(url, ToText(part.Groups["title"].Value), time > 0 && time <= now ? time : now, folder));
                added++;
            }
        }
        return (state, added);
    }

    public static string Export(BookmarkState state)
    {
        var html = new StringBuilder(
            "<!DOCTYPE NETSCAPE-Bookmark-file-1>\n<META HTTP-EQUIV=\"Content-Type\" CONTENT=\"text/html; charset=UTF-8\">\n" +
            "<TITLE>Bookmarks</TITLE>\n<H1>Bookmarks</H1>\n");
        WriteList(html, state, null, "");
        return html.ToString();
    }

    private static void WriteList(StringBuilder html, BookmarkState state, long? parent, string indent)
    {
        html.Append(indent).Append("<DL><p>\n");
        foreach (var folder in state.FoldersIn(parent))
        {
            html.Append(indent).Append("    <DT><H3>").Append(Escape(folder.Name)).Append("</H3>\n");
            WriteList(html, state, folder.Id, indent + "    ");
        }
        foreach (var bookmark in state.BookmarksIn(parent))
        {
            html.Append(indent).Append("    <DT><A HREF=\"").Append(Escape(bookmark.Url))
                .Append("\" ADD_DATE=\"").Append((bookmark.Added / 1000).ToString(CultureInfo.InvariantCulture)).Append("\">")
                .Append(Escape(bookmark.Name)).Append("</A>\n");
        }
        html.Append(indent).Append("</DL><p>\n");
    }

    private static string Escape(string text) =>
        text.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;");

    private static string ToText(string html) => WebUtility.HtmlDecode(Tag().Replace(html, "")).Replace('\u00A0', ' ').Trim();

    // Without backtracking, so no file can make the search take forever
    private const RegexOptions Options = RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.NonBacktracking;

    [GeneratedRegex("""<h3(?:\s[^>]*)?>(?<folder>.*?)</h3>|(?<open><dl[\s>])|(?<close></dl>)|<a\s(?<attributes>[^>]*)>(?<title>.*?)</a>""", Options)]
    private static partial Regex Part();

    [GeneratedRegex("""(?:^|\s)href\s*=\s*"([^"]*)["]""", Options)]
    private static partial Regex Address();

    [GeneratedRegex("""(?:^|\s)add_date\s*=\s*"(\d{1,12})["]""", Options)]
    private static partial Regex Date();

    [GeneratedRegex("<[^>]*>", Options)]
    private static partial Regex Tag();
}
