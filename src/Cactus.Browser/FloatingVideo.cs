using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.Web.WebView2.Core;

namespace Cactus.Browser;

/// <summary>Moves the video of a page into a small window that stays above all others.</summary>
internal static class FloatingVideo
{
    // The biggest one that plays, or else the biggest one. Videos in frames of other sites can't be reached.
    private const string Script = """
        (async () => {
            const roots = [document];
            const videos = [];
            for (const root of roots) {
                for (const element of root.querySelectorAll("*")) {
                    if (element instanceof element.ownerDocument.defaultView.HTMLVideoElement) videos.push(element);
                    if (element.shadowRoot) roots.push(element.shadowRoot);
                    try {
                        if (element.contentDocument) roots.push(element.contentDocument);
                    } catch { }
                }
            }
            for (const root of roots) {
                if (root.nodeType === Node.DOCUMENT_NODE && root.pictureInPictureElement) {
                    await root.exitPictureInPicture();
                    return "closed";
                }
            }
            const size = video => video.offsetWidth * video.offsetHeight + (video.paused ? 0 : 1e9);
            const best = videos.filter(video => video.readyState > 0 && video.videoWidth > 0 && video.offsetWidth > 0).sort((a, b) => size(b) - size(a))[0];
            if (!best) return "none";
            best.disablePictureInPicture = false;
            await best.requestPictureInPicture();
            return "opened";
        })()
        """;

    /// <summary>The second time brings the video back. False when the page has none.</summary>
    public static async Task<bool> ToggleAsync(CoreWebView2 core)
    {
        try
        {
            // The engine only allows this after a click, and the click was in the menu of Cactus
            var answer = await core.CallDevToolsProtocolMethodAsync("Runtime.evaluate", JsonSerializer.Serialize(new
            {
                expression = Script,
                userGesture = true,
                awaitPromise = true,
                returnByValue = true
            }));
            using var json = JsonDocument.Parse(answer);
            return json.RootElement.GetProperty("result").TryGetProperty("value", out var value) && value.ValueKind == JsonValueKind.String
                && value.GetString() is "opened" or "closed";
        }
        catch (Exception e) when (e is COMException or InvalidOperationException or JsonException or KeyNotFoundException or ArgumentException)
        {
            return false;
        }
    }
}
