using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using Cactus.Browser;
using Cactus.Core.Library;
using Cactus.Core.Storage;

namespace Cactus.Tests;

/// <summary>Downloads whose connection breaks in the middle, with the real engine and a server that hangs up.</summary>
public sealed class CutDownloadTests : IDisposable
{
    private const int Size = 400_000;
    private static readonly byte[] File = [.. Enumerable.Range(0, Size).Select(i => (byte)(i * 7 + i / 251))];

    private readonly string folder = Directory.CreateTempSubdirectory("cactus-cut-").FullName;
    private readonly CancellationTokenSource stop = new();
    private readonly System.Collections.Concurrent.ConcurrentQueue<string> ranges = [];
    private TcpListener server = new(IPAddress.Loopback, 0);
    private readonly int port;
    private bool canContinue = true;
    private int cuts = 1;
    private bool goesAway;
    private bool network = true;
    private readonly System.Collections.Concurrent.ConcurrentBag<TcpClient> clients = [];

    public CutDownloadTests()
    {
        server.Start();
        port = ((IPEndPoint)server.LocalEndpoint).Port;
        _ = ServeAsync(server);
    }

    public void Dispose()
    {
        stop.Cancel();
        server.Stop();
        try
        {
            Directory.Delete(folder, recursive: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // The engine can hold a file for a moment longer
        }
    }

    /// <summary>The browser keeps spare connections, which have to break too.</summary>
    private void GoAway()
    {
        server.Stop();
        foreach (var client in clients) client.Dispose();
    }

    private async Task ServeAsync(TcpListener listener)
    {
        try
        {
            while (true) _ = AnswerAsync(await listener.AcceptTcpClientAsync(stop.Token));
        }
        catch (Exception e) when (e is OperationCanceledException or SocketException or ObjectDisposedException)
        {
            // The test is over, or the server is away
        }
    }

    private async Task AnswerAsync(TcpClient client)
    {
        using var _ = client;
        clients.Add(client);
        try
        {
            var stream = client.GetStream();
            var buffer = new byte[8192];
            var length = await stream.ReadAsync(buffer, stop.Token);
            var request = Encoding.ASCII.GetString(buffer, 0, length);
            if (!request.StartsWith("GET /file.bin", StringComparison.Ordinal))
            {
                await stream.WriteAsync("HTTP/1.1 200 OK\r\nContent-Type: text/html\r\nContent-Length: 19\r\nConnection: close\r\n\r\n<title>page</title>"u8.ToArray());
                return;
            }
            var range = Regex.Match(request, @"Range: bytes=(\d+)-", RegexOptions.IgnoreCase);
            ranges.Enqueue(range.Success ? range.Groups[1].Value : "all");
            var from = range.Success && canContinue ? int.Parse(range.Groups[1].Value) : 0;
            var head = (from > 0 ? $"HTTP/1.1 206 Partial Content\r\nContent-Range: bytes {from}-{Size - 1}/{Size}\r\n" : "HTTP/1.1 200 OK\r\n")
                + $"Content-Type: application/octet-stream\r\nContent-Length: {Size - from}\r\nConnection: close\r\n"
                + (canContinue ? "Accept-Ranges: bytes\r\nETag: \"one\"\r\n" : "") + "\r\n";
            await stream.WriteAsync(Encoding.ASCII.GetBytes(head));
            var isCut = Interlocked.Decrement(ref cuts) >= 0;
            var end = isCut ? from + (Size - from) / 2 : Size;
            for (var i = from; i < end; i += 20_000)
            {
                await stream.WriteAsync(File.AsMemory(i, Math.Min(20_000, end - i)), stop.Token);
                await Task.Delay(20, stop.Token);
            }
            // As when the network goes away: no polite goodbye
            if (isCut) client.LingerState = new LingerOption(true, 0);
            if (isCut && goesAway) GoAway();
        }
        catch (Exception e) when (e is IOException or OperationCanceledException or SocketException or ObjectDisposedException)
        {
            // The browser hung up
        }
    }

    private Task RunAsync(Func<DownloadService, WebViewPage, Task> test) => InterfaceThread.RunAsync(async () =>
    {
        var environment = await BrowserEnvironment.CreateAsync(Path.Combine(folder, "web"));
        var downloads = new DownloadService(await LibraryService.LoadAsync(null), () => network);
        using var blocker = new Cactus.AdBlock.AdBlocker(new Cactus.AdBlock.FilterStore(Path.Combine(folder, "lists"), new System.Net.Http.HttpClient()));
        blocker.Apply(new Cactus.AdBlock.BlockSettings(false, [], [], ""));
        var window = new System.Windows.Window { Left = -4000, Top = -4000, Width = 300, Height = 200, ShowActivated = false, ShowInTaskbar = false };
        using var page = new WebViewPage($"http://localhost:{port}/", "", hasOpener: false, isPrivate: false, blocker, new HttpsFirst(), (_, _) => throw new InvalidOperationException());
        window.Content = page.View;
        window.Show();
        page.DownloadStarted += (_, operation) => downloads.Add(page, operation, isPrivate: false);
        await page.StartAsync(environment);
        await WaitAsync(() => page.Title == "page" && !page.IsLoading);
        page.View.CoreWebView2.Profile.DefaultDownloadFolderPath = Directory.CreateDirectory(Path.Combine(folder, "files")).FullName;
        page.Navigate($"http://localhost:{port}/file.bin");
        await WaitAsync(() => downloads.Items.Count == 1);
        try
        {
            await test(downloads, page);
        }
        finally
        {
            window.Close();
        }
    });

    private static async Task WaitAsync(Func<bool> condition, int seconds = 20)
    {
        for (var i = 0; i < seconds * 20 && !condition(); i++) await Task.Delay(50);
        Assert.True(condition());
    }

    private void ComeBack()
    {
        server = new TcpListener(IPAddress.Loopback, port);
        server.Start();
        _ = ServeAsync(server);
    }

    private async Task IsCompleteAsync(DownloadService downloads)
    {
        await WaitAsync(() => downloads.Items is [{ State: DownloadState.Done, IsWaiting: false }]);
        Assert.Equal(File, await System.IO.File.ReadAllBytesAsync(downloads.Items[0].Path));
        // Nothing of the first part stays behind
        Assert.Equal([downloads.Items[0].Path], Directory.GetFiles(Path.Combine(folder, "files")));
    }

    [Theory]
    [InlineData(true, "all,200000")]
    [InlineData(false, "all,all")]
    public async Task AShortBreakLeavesOneDownloadInTheList(bool resumable, string expected)
    {
        canContinue = resumable;
        await RunAsync(async (downloads, _) =>
        {
            await IsCompleteAsync(downloads);
            Assert.Equal(expected, string.Join(",", ranges));
            Assert.False(downloads.HasActive());
        });
    }

    [Theory]
    [InlineData(true, "all,200000")]
    // The server can't continue a file, so it comes again from the start
    [InlineData(false, "all,all")]
    public async Task ADownloadGoesOnWhenTheConnectionIsBack(bool resumable, string expected)
    {
        canContinue = resumable;
        goesAway = true;
        await RunAsync(async (downloads, page) =>
        {
            var ended = 0;
            downloads.Ended += (_, item) => ended += item.State == DownloadState.Done ? 1 : 100;
            await WaitAsync(() => downloads.Items[0].IsWaiting);
            Assert.True(downloads.Items[0].IsActive && downloads.HasActive(page));
            using (var list = new Cactus.Desktop.ViewModels.DownloadsViewModel(downloads, false, _ => true, () => { }, _ => { }))
            {
                Assert.StartsWith("Waiting for the connection", list.Rows[0].Status);
                Assert.True(list.Rows[0].CanResume && !list.Rows[0].IsRunning && !list.IsRunning);
            }
            // Some tries fail
            await Task.Delay(2500);
            Assert.True(downloads.Items[0].IsWaiting);
            ComeBack();
            await IsCompleteAsync(downloads);
            Assert.Equal(expected, string.Join(",", ranges));
            Assert.Equal(1, ended);
        });
    }

    [Fact]
    public async Task WithoutANetworkNothingIsTriedAndTheUserCanCancel()
    {
        goesAway = true;
        network = false;
        await RunAsync(async (downloads, page) =>
        {
            await WaitAsync(() => downloads.Items[0].IsWaiting);
            ComeBack();
            await Task.Delay(3000);
            Assert.True(downloads.Items[0].IsWaiting);
            Assert.Single(ranges);
            // The part of the file, and one of the user that is none of our business
            Assert.Single(Directory.GetFiles(Path.Combine(folder, "files")));
            await System.IO.File.WriteAllBytesAsync(Path.Combine(folder, "files", "other.bin"), new byte[200_000]);
            downloads.Cancel(downloads.Items[0].Id);
            Assert.Equal(DownloadState.Cancelled, downloads.Items[0].State);
            Assert.False(downloads.HasActive(page));
            Assert.False(downloads.Items[0].IsWaiting);
            network = true;
            await Task.Delay(1500);
            Assert.Single(ranges);

            Assert.Equal(["other.bin"], Directory.GetFiles(Path.Combine(folder, "files")).Select(Path.GetFileName));
        });
    }
}
