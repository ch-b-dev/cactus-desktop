using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Web.WebView2.Core;

namespace Cactus.Browser;

/// <param name="IsCut">The page is longer than the picture.</param>
public sealed record PagePicture(BitmapSource Image, bool IsCut);

/// <summary>Turns a page into a picture.</summary>
internal static class Screenshot
{
    // More would need too much memory, and many programs can't open it
    internal const int MaxHeight = 30_000;

    // The engine draws bigger ones wrong
    private const int MaxPart = 8_000;

    /// <summary>What the user sees now. Null when the page is gone.</summary>
    public static async Task<BitmapSource?> TakeVisibleAsync(CoreWebView2 core)
    {
        try
        {
            using var stream = new MemoryStream();
            await core.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, stream);
            stream.Position = 0;
            return Read(stream);
        }
        catch (Exception e) when (IsGone(e))
        {
            return null;
        }
    }

    /// <summary>The whole page, also what is outside the window.</summary>
    public static async Task<PagePicture?> TakeAllAsync(CoreWebView2 core, int maxHeight = MaxHeight, int maxPart = MaxPart)
    {
        try
        {
            // Bars that stay on the screen are drawn where the page is scrolled to, and belong to the top
            var scrolled = await core.ExecuteScriptAsync("(() => { const at = [scrollX, scrollY]; scrollTo({ left: 0, top: 0, behavior: 'instant' }); return at; })()");
            try
            {
                return await TakeAllFromTopAsync(core, maxHeight, maxPart);
            }
            finally
            {
                await core.ExecuteScriptAsync($"(at => scrollTo({{ left: at[0], top: at[1], behavior: 'instant' }}))({scrolled})");
            }
        }
        catch (Exception e) when (IsGone(e))
        {
            return null;
        }
    }

    private static async Task<PagePicture> TakeAllFromTopAsync(CoreWebView2 core, int maxHeight, int maxPart)
    {
        using var metrics = JsonDocument.Parse(await core.CallDevToolsProtocolMethodAsync("Page.getLayoutMetrics", "{}"));
        // This one has the zoom in it, as the engine wants it for a part of the page
        var size = metrics.RootElement.GetProperty("contentSize");
        var (width, height) = (size.GetProperty("width").GetDouble(), size.GetProperty("height").GetDouble());
        var zoom = height / metrics.RootElement.GetProperty("cssContentSize").GetProperty("height").GetDouble();
        // Pixels of the screen for each of these
        var scale = JsonSerializer.Deserialize<double>(await core.ExecuteScriptAsync("devicePixelRatio")) / zoom;
        var shownHeight = Math.Min(height, Math.Floor(maxHeight / scale));
        var partHeight = Math.Floor(maxPart / scale);
        var parts = new List<BitmapSource>();
        for (double top = 0; top < shownHeight; top += partHeight)
        {
            parts.Add(await TakePartAsync(core, new Rect(0, top, width, Math.Min(partHeight, shownHeight - top))));
        }
        return new PagePicture(parts.Count == 1 ? parts[0] : Join(parts), shownHeight < height);
    }

    private static async Task<BitmapSource> TakePartAsync(CoreWebView2 core, Rect part)
    {
        var answer = await core.CallDevToolsProtocolMethodAsync("Page.captureScreenshot", JsonSerializer.Serialize(new
        {
            format = "png",
            captureBeyondViewport = true,
            clip = new { x = part.X, y = part.Y, width = part.Width, height = part.Height, scale = 1 }
        }));
        using var json = JsonDocument.Parse(answer);
        using var stream = new MemoryStream(json.RootElement.GetProperty("data").GetBytesFromBase64());
        return Read(stream);
    }

    private static BitmapSource Read(Stream stream)
    {
        var image = new FormatConvertedBitmap(BitmapFrame.Create(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad), PixelFormats.Bgr32, null, 0);
        image.Freeze();
        return image;
    }

    private static WriteableBitmap Join(List<BitmapSource> parts)
    {
        var width = parts.Min(part => part.PixelWidth);
        var all = new WriteableBitmap(width, parts.Sum(part => part.PixelHeight), 96, 96, PixelFormats.Bgr32, null);
        var top = 0;
        foreach (var part in parts)
        {
            all.Lock();
            part.CopyPixels(new Int32Rect(0, 0, width, part.PixelHeight), all.BackBuffer + top * all.BackBufferStride, part.PixelHeight * all.BackBufferStride, all.BackBufferStride);
            all.AddDirtyRect(new Int32Rect(0, top, width, part.PixelHeight));
            all.Unlock();
            top += part.PixelHeight;
        }
        all.Freeze();
        return all;
    }

    private static bool IsGone(Exception e) => e is COMException or InvalidOperationException or JsonException or KeyNotFoundException or ArgumentException or FileFormatException;
}
