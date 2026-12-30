using System.Text.Json;

namespace Cactus.Core;

/// <summary>Asks the search engine how a search could go on. It gets the typed text, but no cookies.</summary>
public sealed class SearchSuggestions(HttpMessageHandler? handler = null)
{
    private const int MaxTyped = 100;
    private const int MaxAnswer = 64 * 1024;
    private const int MaxResults = 8;

    private readonly HttpClient client = MakeClient(handler ?? new SocketsHttpHandler { UseCookies = false });

    /// <summary>Empty when the engine can't be reached, because the search works without this.</summary>
    public async Task<IReadOnlyList<string>> GetAsync(SearchEngine engine, string typed, CancellationToken cancellation = default)
    {
        var text = typed.Trim();
        if (!IsSearch(text)) return [];
        try
        {
            return Parse(await client.GetStringAsync(engine.Suggestions + Uri.EscapeDataString(text), cancellation).ConfigureAwait(false));
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException)
        {
            return [];
        }
    }

    /// <summary>An address that is complete isn't the business of the search engine.</summary>
    public static bool IsSearch(string text) =>
        text.Length is > 0 and <= MaxTyped && !text.Contains("://", StringComparison.Ordinal) &&
        AddressInput.ToUrl(text, SearchEngine.DuckDuckGo) == SearchEngine.DuckDuckGo.SearchUrl(text);

    /// <summary>All engines answer with the typed text and then a list: <c>["cact",["cactus","cactus flower"]]</c>.</summary>
    public static IReadOnlyList<string> Parse(string answer)
    {
        try
        {
            using var json = JsonDocument.Parse(answer);
            if (json.RootElement is not { ValueKind: JsonValueKind.Array } root || root.GetArrayLength() < 2 || root[1].ValueKind != JsonValueKind.Array) return [];
            return
            [
                .. root[1].EnumerateArray().Where(item => item.ValueKind == JsonValueKind.String).Select(item => item.GetString()!.Trim())
                    .Where(item => item.Length > 0).Distinct().Take(MaxResults)
            ];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    private static HttpClient MakeClient(HttpMessageHandler handler)
    {
        var client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(4), MaxResponseContentBufferSize = MaxAnswer };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("Cactus-Desktop");
        return client;
    }
}
