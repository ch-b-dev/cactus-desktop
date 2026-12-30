using System.Collections.Concurrent;
using System.Net;
using System.Net.Http;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using Cactus.AdBlock;
using Cactus.Browser;
using Cactus.Core;

namespace Cactus.Tests;

/// <summary>Security of real pages. The names end in .example and only lead to servers in this test.</summary>
public sealed class SecurePageTests : IDisposable
{
    private readonly string folder = Directory.CreateTempSubdirectory("cactus-secure-").FullName;
    private readonly Server plain = new(null);
    private readonly Server selfMade = new(MakeCertificate());
    private readonly Server silent = new(null, isSilent: true);
    private readonly Server hangup = new(null, isClosing: true);
    private readonly HttpsFirst https = new();

    public void Dispose()
    {
        plain.Dispose();
        selfMade.Dispose();
        silent.Dispose();
        hangup.Dispose();
        try
        {
            Directory.Delete(folder, recursive: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // The engine can hold a file for a moment longer
        }
    }

    [Fact]
    public async Task PagesWithoutEncryptionNeedConsent() => await RunAsync(async open =>
    {
        var page = await open("http://plain.example/one");
        await WaitAsync(() => page.InsecureUrl is not null);
        Assert.Equal("http://plain.example/one", page.InsecureUrl);
        Assert.Empty(plain.Requests);
        page.OpenInsecure();
        await WaitAsync(() => page.Title == "/one" && !page.IsLoading);
        Assert.Null(page.InsecureUrl);
        page.Navigate("http://plain.example/two");
        await WaitAsync(() => page.Title == "/two" && !page.IsLoading);
        page.Navigate("http://other.example/");
        await WaitAsync(() => page.InsecureUrl == "http://other.example/");
        Assert.DoesNotContain(plain.Requests, request => request.Contains("other.example"));
    });

    [Fact]
    public async Task EverySiteWithoutEncryptionIsReported() => await RunAsync(async open =>
    {
        var page = await open($"http://localhost:{plain.Port}/start");
        await WaitAsync(() => page.Title == "/start" && !page.IsLoading);
        for (var i = 0; i < 30; i++)
        {
            // Some refuse the connection, others accept it and hang up
            var url = $"http://{(i % 2 == 0 ? "closed" : "hangup")}{i}.example/";
            page.Navigate(url);
            await WaitAsync(() => page.InsecureUrl == url);
        }
        // Meanwhile, the engine tries it again by itself
        await Task.Delay(3000);
        Assert.NotNull(page.InsecureUrl);
        var before = plain.Requests.Count;
        page.OpenInsecure();
        await WaitAsync(() => page.Title == "/" && !page.IsLoading);
        Assert.True(plain.Requests.Count > before);
    });

    [Fact]
    public async Task NothingIsSentBeforeTheConsent() => await RunAsync(async open =>
    {
        var page = await open($"http://localhost:{plain.Port}/start");
        await WaitAsync(() => page.Title == "/start" && !page.IsLoading);
        // Cancelling a page can come too late for its request, but not always
        for (var i = 0; i < 40; i++)
        {
            page.Navigate($"http://site{i}.example/secret");
            await Task.Delay(100);
        }
        Assert.Equal(0, plain.Requests.Count(request => request.StartsWith("GET /secret")));
    });

    [Fact]
    public async Task ABadCertificateIsNeverAccepted() => await RunAsync(async open =>
    {
        var page = await open("https://selfmade.example/");
        await WaitAsync(() => page.Problem == PageProblem.BadCertificate && !page.IsLoading);
        Assert.Null(page.InsecureUrl);
        Assert.Empty(selfMade.Requests);
        // The page without encryption can still be chosen, but not the one with the bad certificate
        page.Navigate("http://selfmade.example/x");
        await WaitAsync(() => page.InsecureUrl == "http://selfmade.example/x");
        Assert.Null(page.Problem);
        Assert.Empty(selfMade.Requests);
    });

    [Fact]
    public async Task AServerThatNeverAnswersIsReportedSoon() => await RunAsync(async open =>
    {
        var page = await open("http://silent.example/");
        await WaitAsync(() => page.InsecureUrl is not null);
        page.OpenInsecure();
        await WaitAsync(() => page.Title == "/" && !page.IsLoading);
    });

    [Fact]
    public async Task FormsKeepWhatTheySend() => await RunAsync(async open =>
    {
        var page = await open($"http://localhost:{plain.Port}/form");
        await WaitAsync(() => page.Title == "/form" && !page.IsLoading);
        await page.View.ExecuteScriptAsync(
            "document.body.innerHTML = '<form method=post action=\"http://plain.example/send\"><input name=a value=kept></form>'; document.forms[0].submit()");
        await WaitAsync(() => plain.Requests.Any(request => request.StartsWith("POST /send") && request.EndsWith("a=kept")));
    });

    [Fact]
    public async Task PermissionsNeedAnAnswer() => await RunAsync(async open =>
    {
        var address = $"http://localhost:{plain.Port}/ask";
        var page = await open(address);
        await WaitAsync(() => page.Title == "/ask" && !page.IsLoading);
        var data = new SiteData(() => Task.FromResult(page));
        await page.View.ExecuteScriptAsync("Notification.requestPermission().then(r => document.title = r)");
        await WaitAsync(() => page.Question is not null);
        Assert.Equal(SitePermission.Notifications, page.Question!.Permission);
        page.Question.Answer(true);
        await WaitAsync(() => page.Title == "granted");
        Assert.Null(page.Question);
        var saved = Assert.Single(await data.GetPermissionsAsync());
        Assert.True(saved.IsAllowed);
        await data.ForgetPermissionAsync(saved);
        Assert.Empty(await data.GetPermissionsAsync());

        // Going away is no answer, and must not leave the question on the next page
        await page.View.ExecuteScriptAsync("navigator.geolocation.getCurrentPosition(() => 0, () => 0)");
        await WaitAsync(() => page.Question?.Permission == SitePermission.Location);
        page.Navigate(address + "2");
        await WaitAsync(() => page.Title == "/ask2" && !page.IsLoading);
        Assert.Null(page.Question);
        Assert.Empty(await data.GetPermissionsAsync());
    });

    [Fact]
    public async Task DataOfSitesCanBeDeleted() => await RunAsync(async open =>
    {
        https.Allow("http://www.mine.example", isPrivate: false);
        var page = await open("http://www.mine.example/");
        await WaitAsync(() => page.Title == "/" && !page.IsLoading);
        var cookies = page.View.CoreWebView2.CookieManager;
        var data = new SiteData(() => Task.FromResult(page));
        string[] domains =
            [".mine.example", "www.mine.example", ".notmine.example", ".google.com", "accounts.google.com", ".google.co.uk", ".youtube.com"];
        foreach (var domain in domains)
        {
            var cookie = cookies.CreateCookie("test", "1", domain, "/");
            cookie.Expires = DateTime.Now.AddDays(1);
            cookies.AddOrUpdateCookie(cookie);
        }
        await page.View.ExecuteScriptAsync("localStorage.x = 1");
        Assert.Equal(7, (await DomainsAsync()).Split(' ').Length);

        await data.ClearSiteAsync(page.Url);
        Assert.Equal(".google.co.uk .google.com .notmine.example .youtube.com accounts.google.com", await DomainsAsync());
        Assert.Equal("0", await page.View.ExecuteScriptAsync("localStorage.length"));

        await data.ClearGoogleAsync();
        Assert.Equal(".notmine.example", await DomainsAsync());
        await data.ClearAllAsync();
        Assert.Equal("", await DomainsAsync());

        async Task<string> DomainsAsync() =>
            string.Join(" ", (await cookies.GetCookiesAsync("")).Select(cookie => cookie.Domain).Order(StringComparer.Ordinal));
    });

    private Task RunAsync(Func<Func<string, Task<WebViewPage>>, Task> test) => InterfaceThread.RunAsync(async () =>
    {
        // Nothing listens on port 1
        var rules = $"MAP selfmade.example:443 127.0.0.1:{selfMade.Port}, MAP silent.example:443 127.0.0.1:{silent.Port}, "
            + $"MAP hangup*.example:443 127.0.0.1:{hangup.Port}, "
            + $"MAP *.example:443 127.0.0.1:1, MAP *.example:80 127.0.0.1:{plain.Port}";
        var environment = await BrowserEnvironment.CreateAsync(Path.Combine(folder, "web"), $"--host-resolver-rules=\"{rules}\"");
        using var client = new HttpClient();
        using var blocker = new AdBlocker(new FilterStore(folder, client));
        var panel = new Grid();
        var window = new Window
        {
            Content = panel, Left = -4000, Top = -4000, Width = 400, Height = 300,
            WindowStartupLocation = WindowStartupLocation.Manual, ShowActivated = false, ShowInTaskbar = false
        };
        window.Show();
        var pages = new List<WebViewPage>();
        try
        {
            await test(async url =>
            {
                var page = new WebViewPage(url, "", false, false, blocker, https, (_, _) => throw new InvalidOperationException("No pop-ups here"));
                pages.Add(page);
                panel.Children.Add(page.View);
                await page.StartAsync(environment);
                return page;
            });
        }
        finally
        {
            foreach (var page in pages) page.Dispose();
            window.Close();
        }
    });

    private static async Task WaitAsync(Func<bool> condition)
    {
        for (var i = 0; i < 300 && !condition(); i++) await Task.Delay(50);
        Assert.True(condition());
    }

    private static X509Certificate2 MakeCertificate()
    {
        using var key = RSA.Create(2048);
        var request = new CertificateRequest("CN=selfmade.example", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        using var certificate = request.CreateSelfSigned(DateTimeOffset.Now.AddDays(-1), DateTimeOffset.Now.AddDays(1));
        // Windows can't use a key for a server while it only exists in this object
        return X509CertificateLoader.LoadPkcs12(certificate.Export(X509ContentType.Pfx), null);
    }

    /// <summary>Answers every request with its path as the title. HttpListener would refuse the made-up names.</summary>
    private sealed class Server : IDisposable
    {
        private readonly TcpListener listener = new(IPAddress.Loopback, 0);
        private readonly X509Certificate2? certificate;
        private readonly bool isSilent;
        private readonly bool isClosing;

        public Server(X509Certificate2? certificate, bool isSilent = false, bool isClosing = false)
        {
            this.isClosing = isClosing;
            this.certificate = certificate;
            this.isSilent = isSilent;
            listener.Start();
            Port = ((IPEndPoint)listener.LocalEndpoint).Port;
            _ = AcceptAsync();
        }

        public int Port { get; }

        public ConcurrentQueue<string> Requests { get; } = [];

        public void Dispose()
        {
            listener.Stop();
            certificate?.Dispose();
        }

        private async Task AcceptAsync()
        {
            try
            {
                while (true) _ = AnswerAsync(await listener.AcceptTcpClientAsync());
            }
            catch (Exception e) when (e is SocketException or ObjectDisposedException)
            {
                // The test is over
            }
        }

        private async Task AnswerAsync(TcpClient client)
        {
            try
            {
                using (client)
                {
                    if (isClosing) return;
                    if (isSilent) await Task.Delay(30_000);
                    Stream stream = client.GetStream();
                    if (certificate is not null)
                    {
                        var secure = new SslStream(stream);
                        await secure.AuthenticateAsServerAsync(certificate);
                        stream = secure;
                    }
                    var buffer = new byte[65536];
                    var text = "";
                    while (!IsComplete(text))
                    {
                        var count = await stream.ReadAsync(buffer);
                        if (count == 0) return;
                        text += Encoding.UTF8.GetString(buffer, 0, count);
                    }
                    Requests.Enqueue(text);
                    var body = $"<title>{text.Split(' ')[1]}</title><body>";
                    await stream.WriteAsync(Encoding.UTF8.GetBytes(
                        $"HTTP/1.1 200 OK\r\nContent-Type: text/html\r\nContent-Length: {body.Length}\r\nConnection: close\r\n\r\n{body}"));
                }
            }
            catch (Exception e) when (e is IOException or AuthenticationException or ObjectDisposedException)
            {
                // The browser gave up, for example because of the certificate
            }
        }

        private static bool IsComplete(string request)
        {
            var end = request.IndexOf("\r\n\r\n", StringComparison.Ordinal);
            if (end < 0) return false;
            var length = request.Split("\r\n").FirstOrDefault(line => line.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase));
            return request.Length - end - 4 >= int.Parse(length?[15..] ?? "0");
        }
    }
}
