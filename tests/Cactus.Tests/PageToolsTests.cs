using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Windows;
using Cactus.AdBlock;
using Cactus.Browser;

namespace Cactus.Tests;

/// <summary>What Cactus does with an open page, with the real engine.</summary>
public sealed class PageToolsTests : IDisposable
{
    private static readonly ReaderColors Colors = new("rgb(1, 2, 3)", "rgb(4, 5, 6)", "gray", "green", "black", "dark");

    private readonly string folder = Directory.CreateTempSubdirectory("cactus-tools-").FullName;
    private readonly HttpListener server = new();
    private readonly string address;
    private string html = "";
    private string? policy;

    public PageToolsTests()
    {
        using (var probe = new TcpListener(IPAddress.Loopback, 0))
        {
            probe.Start();
            address = $"http://localhost:{((IPEndPoint)probe.LocalEndpoint).Port}/";
        }
        server.Prefixes.Add(address);
        server.Start();
        _ = ServeAsync();
    }

    public void Dispose()
    {
        server.Close();
        try
        {
            Directory.Delete(folder, recursive: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // The engine can hold a file for a moment longer
        }
    }

    private async Task ServeAsync()
    {
        try
        {
            while (true)
            {
                var context = await server.GetContextAsync();
                context.Response.ContentType = "text/html; charset=utf-8";
                if (policy is not null) context.Response.Headers["Content-Security-Policy"] = policy;
                await context.Response.OutputStream.WriteAsync(Encoding.UTF8.GetBytes(html));
                context.Response.Close();
            }
        }
        catch (Exception e) when (e is HttpListenerException or ObjectDisposedException)
        {
            // The test is over
        }
    }

    private Task RunAsync(Func<WebViewPage, Task> test) => InterfaceThread.RunAsync(async () =>
    {
        var environment = await BrowserEnvironment.CreateAsync(Path.Combine(folder, "web"));
        using var blocker = new AdBlocker(new FilterStore(Path.Combine(folder, "lists"), new HttpClient()));
        blocker.Apply(new BlockSettings(false, [], [], ""));
        var window = new Window { Left = -4000, Top = -4000, Width = 700, Height = 500, WindowStyle = WindowStyle.None, ResizeMode = ResizeMode.NoResize, ShowActivated = false, ShowInTaskbar = false };
        using var page = new WebViewPage(address, "", hasOpener: false, isPrivate: false, blocker, new HttpsFirst(), (_, _) => throw new InvalidOperationException());
        window.Content = page.View;
        window.Show();
        try
        {
            await page.StartAsync(environment);
            await WaitAsync(() => page.IsShown && !page.IsLoading);
            await test(page);
        }
        finally
        {
            window.Close();
        }
    });

    private static async Task WaitAsync(Func<bool> condition)
    {
        for (var i = 0; i < 300 && !condition(); i++) await Task.Delay(50);
        Assert.True(condition());
    }

    private static async Task<string?> AskAsync(WebViewPage page, string script) =>
        JsonSerializer.Deserialize<JsonElement>(await page.View.ExecuteScriptAsync(script)).ToString();

    private static readonly string Text = string.Concat(Enumerable.Repeat("Words of a long article, one after the other. ", 8));

    private static readonly string Article = $$"""
        <title>Site - Story</title><nav><p>{{Text}}</p></nav>
        <main><h1>The story</h1><p>{{Text}}</p><p onclick="hacked = 1">{{Text}}<a href="javascript:hacked = 1">bad</a> <a href="/next">good</a></p>
        <script>loads = (window.loads || 0) + 1</script><img src=x onerror="errors = (window.errors || 0) + 1">
        <div class="related-box"><p>{{Text}}</p></div><p>{{Text}}</p></main><footer><p>{{Text}}</p></footer>
        <script>attach = Element.prototype.attachShadow; Element.prototype.attachShadow = function() { return shadow = attach.apply(this, arguments); };</script>
        """;

    [Theory]
    [InlineData(null)]
    // As strict as a site can be
    [InlineData("default-src 'none'; script-src 'unsafe-inline'; style-src 'none'; require-trusted-types-for 'script'")]
    public async Task TheReaderOnlyShowsTheArticle(string? contentPolicy)
    {
        html = Article;
        policy = contentPolicy;
        await RunAsync(async page =>
        {
            await WaitAsync(() => page.HasArticle);
            Assert.True(await page.ToggleReaderAsync(Colors));
            Assert.Equal("The story", await AskAsync(page, "shadow.querySelector('h1').textContent"));
            Assert.Equal("3", await AskAsync(page, "shadow.querySelectorAll('p').length"));
            Assert.Equal("1", await AskAsync(page, "shadow.querySelectorAll('h1').length"));
            // Nothing that runs comes along
            Assert.Equal("1", await AskAsync(page, "shadow.querySelectorAll('a').length"));
            Assert.Equal("0", await AskAsync(page, "shadow.querySelectorAll('script, [onclick], [onerror]').length"));
            Assert.Equal("1", await AskAsync(page, "loads"));
            Assert.Equal("true", (await AskAsync(page, "window.hacked === undefined"))!.ToLowerInvariant());
            // The page can't change its look
            Assert.Equal("rgb(1, 2, 3)", await AskAsync(page, "getComputedStyle(shadow.host).backgroundColor"));
            Assert.Equal("680px", await AskAsync(page, "getComputedStyle(shadow.querySelector('article')).maxWidth"));
            Assert.Equal(address, page.Url);

            Assert.True(await page.ToggleReaderAsync(Colors));
            Assert.Equal("false", (await AskAsync(page, "shadow.host.isConnected"))!.ToLowerInvariant());
            Assert.Equal("", await AskAsync(page, "document.documentElement.style.overflow"));
            // Esc closes it too
            await page.ToggleReaderAsync(Colors);
            await AskAsync(page, "dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape' }))");
            Assert.Equal("false", (await AskAsync(page, "shadow.host.isConnected"))!.ToLowerInvariant());
        });
    }

    [Theory]
    [InlineData("A page: \"what?\" / more ", "A page what more")]
    [InlineData("...", "Screenshot")]
    [InlineData("", "Screenshot")]
    public void PicturesGetSafeNames(string title, string expected) => Assert.Equal(expected, Cactus.Desktop.PictureFiles.NameOf(title));

    [Fact]
    public void LongNamesAreCutBetweenLetters()
    {
        var name = Cactus.Desktop.PictureFiles.NameOf(new string('a', 79) + "🌵🌵");
        Assert.Equal(new string('a', 79), name);
    }

    [Fact]
    public async Task APageWithoutAnArticleHasNoReader()
    {
        html = "<title>shop</title><h1>Shop</h1>" + string.Concat(Enumerable.Repeat("<div><p>Short</p><a href=/x>Buy</a></div>", 50));
        await RunAsync(async page =>
        {
            Assert.False(await page.ToggleReaderAsync(Colors));
            Assert.False(page.HasArticle);
        });
    }

    // Rows of 100 pixels with their number as the blue part of the color, under a bar that stays at the top
    private static readonly string Rows = "<title>rows</title><style>* { margin: 0 } div { height: 100px }</style><header style='position: fixed; top: 0; height: 20px; width: 100%; background: rgb(255, 0, 0)'></header>"
        + string.Concat(Enumerable.Range(0, 100).Select(i => $"<div style='background: rgb(0, 200, {i})'></div>"));

    private static (byte Red, byte Green, byte Blue) ColorAt(System.Windows.Media.Imaging.BitmapSource image, double x, double y)
    {
        var pixel = new byte[4];
        image.CopyPixels(new Int32Rect((int)x, (int)y, 1, 1), pixel, 4, 0);
        return (pixel[2], pixel[1], pixel[0]);
    }

    [Theory]
    [InlineData(1, 30_000, 8_000)]
    [InlineData(1, 30_000, 3_000)]
    [InlineData(1.5, 30_000, 4_000)]
    [InlineData(1, 2_500, 1_000)]
    public async Task AScreenshotHasTheWholePage(double zoom, int maxHeight, int maxPart)
    {
        html = Rows;
        await RunAsync(async page =>
        {
            page.Zoom = zoom;
            await Task.Delay(300);
            await page.View.ExecuteScriptAsync("scrollTo(0, 4000)");
            var scale = double.Parse((await AskAsync(page, "devicePixelRatio"))!, System.Globalization.CultureInfo.InvariantCulture);
            var picture = await Screenshot.TakeAllAsync(page.View.CoreWebView2, maxHeight, maxPart);
            Assert.NotNull(picture);
            var height = Math.Min(10_000 * scale, maxHeight);
            Assert.InRange(picture.Image.PixelHeight, height - 2 * scale, height + 2 * scale);
            Assert.Equal(height < 10_000 * scale, picture.IsCut);
            for (var row = 0; row < Math.Floor(height / scale / 100); row++)
            {
                Assert.Equal((0, 200, (byte)row), ColorAt(picture.Image, picture.Image.PixelWidth / 2, (row * 100 + 50) * scale));
                // The bar is only there once
                if (row > 0) Assert.Equal((0, 200, (byte)row), ColorAt(picture.Image, 10, (row * 100 + 5) * scale));
            }
            // The page is where it was
            Assert.InRange(double.Parse((await AskAsync(page, "scrollY"))!, System.Globalization.CultureInfo.InvariantCulture), 3999, 4001);
            Assert.Equal(700 * scale / zoom, (await page.TakeVisibleAsync())!.PixelWidth, 2.0);
        });
    }

    // A video that does float would open a window on the desktop of whoever runs the tests
    [Fact]
    public async Task WithoutAVideoNothingFloats()
    {
        html = Rows;
        await RunAsync(async page => Assert.False(await page.ToggleFloatingVideoAsync()));
    }
}
