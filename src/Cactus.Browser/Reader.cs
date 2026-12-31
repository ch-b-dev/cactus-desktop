using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.Web.WebView2.Core;

namespace Cactus.Browser;

/// <summary>Colors as a style sheet writes them.</summary>
public sealed record ReaderColors(string Background, string Text, string Quiet, string Accent, string Field, string Scheme);

/// <summary>Shows only the text and the pictures of an article. The page and its address stay the same.</summary>
internal static class Reader
{
    private static readonly string Script = Load();
    private static readonly JsonSerializerOptions Names = new(JsonSerializerDefaults.Web);

    public static async Task<bool> FindsArticleAsync(CoreWebView2 core) => await RunAsync(core, "check", null) == "found";

    /// <summary>False when the page has no article.</summary>
    public static async Task<bool> ToggleAsync(CoreWebView2 core, ReaderColors colors) => await RunAsync(core, "toggle", colors) is "opened" or "closed";

    private static async Task<string?> RunAsync(CoreWebView2 core, string mode, ReaderColors? colors)
    {
        try
        {
            var result = await core.ExecuteScriptAsync($"({Script})({JsonSerializer.Serialize(mode)}, {JsonSerializer.Serialize(colors, Names)})");
            return JsonSerializer.Deserialize<string?>(result);
        }
        catch (Exception e) when (e is COMException or InvalidOperationException or JsonException)
        {
            // The page is gone already
            return null;
        }
    }

    private static string Load()
    {
        using var reader = new System.IO.StreamReader(typeof(Reader).Assembly.GetManifestResourceStream("Reader.js")!);
        // The browser wants one expression, so nothing may come before it
        var text = reader.ReadToEnd();
        return text[text.IndexOf("(mode, colors)", StringComparison.Ordinal)..].TrimEnd();
    }
}
