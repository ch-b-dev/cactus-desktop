using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Cactus.Browser;
using Microsoft.Web.WebView2.Core;
using static Cactus.Tests.InterfaceThread;

namespace Cactus.Tests;

/// <summary>These run the real WebView2 engine, without a window, against a small local web server.</summary>
public sealed class BrowserEngineTests : IDisposable
{
    private readonly string folder = Directory.CreateTempSubdirectory("cactus-engine-").FullName;
    private readonly HttpListener server = new();
    private readonly string address;
    private readonly List<string> cookies = [];
    private readonly List<string> agents = [];

    public BrowserEngineTests()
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
            // The engine can hold a file for a moment longer. Windows cleans its temporary folder later.
        }
    }

    [Fact]
    public async Task SignInCookiesSurviveARestart()
    {
        await RunAsync(() => VisitAsync(_ => Task.CompletedTask));
        await RunAsync(() => VisitAsync(_ => Task.CompletedTask));
        Assert.Equal(["", "signed=in"], cookies);
    }

    [Fact]
    public async Task TheStartPageKeepsItsAddress() => await RunAsync(() => VisitAsync(async core =>
    {
        var loaded = new TaskCompletionSource();
        core.NavigationCompleted += (_, _) => loaded.TrySetResult();
        core.Navigate(Cactus.Core.StartPage.Url);
        await loaded.Task.WaitAsync(TimeSpan.FromSeconds(30));
        Assert.Equal(Cactus.Core.StartPage.Url, core.Source);
        Assert.True(core.CanGoBack);
    }));

    [Fact]
    public async Task PagesCantReachTheApp() => await RunAsync(() => VisitAsync(core =>
    {
        Assert.False(core.Settings.AreHostObjectsAllowed);
        Assert.False(core.Settings.IsWebMessageEnabled);
        Assert.True(core.Settings.IsReputationCheckingRequired);
        return Task.CompletedTask;
    }));

    [Fact]
    public async Task TheBrowserDoesNotHideWhatItIs()
    {
        var before = "";
        await RunAsync(() => VisitAsync(core =>
        {
            before = core.Settings.UserAgent;
            return Task.CompletedTask;
        }));
        Assert.Contains("Edg/", before);
        Assert.Equal([before], agents);
    }

    [Fact]
    public async Task ABadCertificateNeverOpensAPage()
    {
        using var key = RSA.Create(2048);
        var request = new CertificateRequest("CN=localhost", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        using var selfSigned = request.CreateSelfSigned(DateTimeOffset.Now.AddDays(-1), DateTimeOffset.Now.AddDays(1));
        // Windows only accepts a server key that went through a file format
        using var certificate = X509CertificateLoader.LoadPkcs12(selfSigned.Export(X509ContentType.Pfx), null);
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var requests = 0;
        _ = Task.Run(async () =>
        {
            while (true)
            {
                using var client = await listener.AcceptTcpClientAsync();
                await using var tls = new SslStream(client.GetStream());
                try
                {
                    await tls.AuthenticateAsServerAsync(certificate);
                    if (await tls.ReadAsync(new byte[1024]) > 0) requests++;
                }
                catch (Exception e) when (e is IOException or System.Security.Authentication.AuthenticationException)
                {
                    // The browser hung up, as it should
                }
            }
        }, TestContext.Current.CancellationToken);

        await RunAsync(() => VisitAsync(async core =>
        {
            var asked = false;
            core.ServerCertificateErrorDetected += (_, e) => asked = e.Action == CoreWebView2ServerCertificateErrorAction.Cancel;
            var finished = new TaskCompletionSource<CoreWebView2NavigationCompletedEventArgs>();
            core.NavigationCompleted += (_, e) => finished.TrySetResult(e);
            core.Navigate($"https://localhost:{((IPEndPoint)listener.LocalEndpoint).Port}/");
            var result = await finished.Task.WaitAsync(TimeSpan.FromSeconds(30));
            Assert.False(result.IsSuccess);
            Assert.True(asked);
        }));
        Assert.Equal(0, requests);
    }

    private async Task ServeAsync()
    {
        try
        {
            while (true)
            {
                var context = await server.GetContextAsync();
                if (context.Request.Url?.AbsolutePath == "/")
                {
                    cookies.Add(context.Request.Headers["Cookie"] ?? "");
                    agents.Add(context.Request.UserAgent ?? "");
                    context.Response.Headers["Set-Cookie"] = "signed=in; Max-Age=86400; HttpOnly";
                    context.Response.ContentType = "text/html";
                }
                context.Response.Close();
            }
        }
        catch (Exception e) when (e is HttpListenerException or ObjectDisposedException)
        {
            // The test is over
        }
    }

    /// <summary>Starts the engine, opens the test page and waits until the engine has completely closed.</summary>
    private async Task VisitAsync(Func<CoreWebView2, Task> check)
    {
        var environment = await BrowserEnvironment.CreateAsync(folder);
        var exited = new TaskCompletionSource();
        environment.Core.BrowserProcessExited += (_, _) => exited.TrySetResult();
        var messageOnly = new IntPtr(-3);
        var controller = await environment.Core.CreateCoreWebView2ControllerAsync(messageOnly, environment.CreatePageOptions());
        try
        {
            BrowserEnvironment.Secure(controller.CoreWebView2);
            var loaded = new TaskCompletionSource<bool>();
            controller.CoreWebView2.NavigationCompleted += (_, e) => loaded.TrySetResult(e.IsSuccess);
            controller.CoreWebView2.Navigate(address);
            Assert.True(await loaded.Task.WaitAsync(TimeSpan.FromSeconds(30)));
            await check(controller.CoreWebView2);
        }
        finally
        {
            controller.Close();
        }
        await exited.Task.WaitAsync(TimeSpan.FromSeconds(30));
    }
}
