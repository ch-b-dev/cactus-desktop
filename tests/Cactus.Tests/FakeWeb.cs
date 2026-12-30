using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using Cactus.Core.Updates;

namespace Cactus.Tests;

/// <summary>Answers requests without a network. An address without an answer can't be reached.</summary>
public sealed class FakeWeb : HttpMessageHandler
{
    public Dictionary<string, byte[]> Answers { get; } = [];
    public List<string> Asked { get; } = [];

    /// <summary>For tests that don't care about updates.</summary>
    public static UpdateService NoUpdates() => new(new UpdateSource(new Uri("https://none.example/"), "", "", new Version(1, 0, 0), false), new HttpClient(new FakeWeb()), _ => null, _ => false);

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellation)
    {
        cancellation.ThrowIfCancellationRequested();
        Asked.Add(request.RequestUri!.AbsoluteUri);
        if (!Answers.TryGetValue(request.RequestUri.AbsoluteUri, out var answer)) throw new HttpRequestException("No network");
        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(answer), RequestMessage = request });
    }
}
