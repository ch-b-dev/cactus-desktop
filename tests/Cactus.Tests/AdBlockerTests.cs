using System.Net;
using System.Net.Http;
using Cactus.AdBlock;

namespace Cactus.Tests;

public sealed class AdBlockerTests : IDisposable
{
    private const string Page = "https://www.news.com/story";
    private const string Custom = "https://lists.example/mine.txt";
    private readonly string folder = Directory.CreateTempSubdirectory("cactus-lists-").FullName;
    private readonly FakeSite site = new();
    private readonly FilterStore store;
    private readonly AdBlocker blocker;

    public AdBlockerTests()
    {
        store = new FilterStore(folder, new HttpClient(site));
        blocker = new AdBlocker(store);
    }

    public void Dispose()
    {
        blocker.Dispose();
        Directory.Delete(folder, recursive: true);
    }

    private static BlockSettings On(string[]? allowed = null, string[]? lists = null, string own = "") => new(true, allowed ?? [], lists ?? [], own);

    private static string MainList(string version, string rule) =>
        $"[Adblock Plus 2.0]\n! Version: {version}\n{rule}\n" + string.Join('\n', Enumerable.Range(0, 10_000).Select(i => $"||ad{i}.example^"));

    private bool Blocks(string url) => blocker.Blocks(url, Page, RequestKind.Script);

    [Fact]
    public async Task CompleteNewListsReplaceTheOldOnes()
    {
        blocker.Apply(On());
        await blocker.Ready;
        Assert.False(Blocks("https://new-ad.example/x"));
        site.Pages["easylist.txt"] = MainList("209901010000", "||new-ad.example^");
        site.Pages["easyprivacy.txt"] = MainList("209901020000", "||new-tracker.example^");
        Assert.Empty(await blocker.UpdateAsync());
        Assert.True(Blocks("https://new-ad.example/x"));
        Assert.True(Blocks("https://new-tracker.example/x"));
        Assert.Equal(new DateTimeOffset(2099, 1, 1, 0, 0, 0, TimeSpan.Zero), blocker.ListDate);
        Assert.Equal(2, Directory.GetFiles(folder).Length);
    }

    [Theory]
    [InlineData("<html>Sign in to this Wi-Fi</html>")]
    [InlineData("! Version: 209901010000\n||only-a-few.example^")]
    [InlineData(null)]
    [InlineData("cut")]
    public async Task ABadDownloadChangesNothing(string? content)
    {
        site.Pages["easylist.txt"] = MainList("209901010000", "||good.example^");
        site.Pages["easyprivacy.txt"] = MainList("209901010000", "||good-tracker.example^");
        blocker.Apply(On());
        await blocker.UpdateAsync();
        var before = File.ReadAllText(Path.Combine(folder, "easylist.txt"));

        site.IsCut = content == "cut";
        if (content is null) site.Pages.Remove("easylist.txt");
        else site.Pages["easylist.txt"] = site.IsCut ? MainList("209902010000", "||half.example^") : content;
        Assert.Contains("https://easylist.to/easylist/easylist.txt", await blocker.UpdateAsync());
        Assert.Equal(before, File.ReadAllText(Path.Combine(folder, "easylist.txt")));
        Assert.True(Blocks("https://good.example/x"));
        Assert.Empty(Directory.GetFiles(folder, "*.new"));
    }

    [Fact]
    public async Task ADamagedFileFallsBackToTheListOfTheApp()
    {
        File.WriteAllBytes(Path.Combine(folder, "easylist.txt"), [0, 1, 2, 3]);
        blocker.Apply(On());
        await blocker.Ready;
        Assert.True(Blocks("https://pagead2.googlesyndication.com/pagead/js/adsbygoogle.js"));
    }

    [Fact]
    public async Task CustomLists()
    {
        site.Pages["mine.txt"] = "||mine.example^";
        Assert.False(await blocker.AddListAsync("http://lists.example/mine.txt"));
        Assert.False(await blocker.AddListAsync("https://lists.example/missing.txt"));
        Assert.False(await blocker.AddListAsync("file:///C:/Windows/win.ini"));
        Assert.True(await blocker.AddListAsync(Custom));
        blocker.Apply(On(lists: [Custom]));
        await blocker.Ready;
        Assert.True(Blocks("https://mine.example/x"));
        blocker.Apply(On());
        await blocker.Ready;
        Assert.False(Blocks("https://mine.example/x"));
        blocker.RemoveList(Custom);
        Assert.Empty(Directory.GetFiles(folder));
    }

    [Fact]
    public async Task OwnRulesCanBlockAndAllow()
    {
        const string ad = "https://pagead2.googlesyndication.com/pagead/js/adsbygoogle.js";
        blocker.Apply(On(own: "||own.example^\r\n@@||googlesyndication.com^"));
        await blocker.Ready;
        Assert.True(Blocks("https://own.example/x"));
        Assert.False(Blocks(ad));
    }

    [Fact]
    public async Task SitesCanBeAllowed()
    {
        const string ad = "https://pagead2.googlesyndication.com/pagead/js/adsbygoogle.js";
        blocker.Apply(On(allowed: ["news.com"]));
        await blocker.Ready;
        Assert.False(Blocks(ad));
        Assert.Equal("", blocker.HidingStyle(Page));
        Assert.True(blocker.Blocks(ad, "https://fakenews.com/", RequestKind.Script));
    }

    [Fact]
    public async Task ChoicesInPrivateWindowsAreForgotten()
    {
        blocker.Apply(On());
        await blocker.Ready;
        blocker.ChooseInPrivate(Page, isActive: false);
        Assert.False(blocker.IsActiveOn(Page, isPrivate: true));
        Assert.True(blocker.IsActiveOn(Page));
        blocker.ForgetPrivate();
        Assert.True(blocker.IsActiveOn(Page, isPrivate: true));
    }

    [Fact]
    public async Task SwitchedOffItBlocksNothing()
    {
        blocker.Apply(On(own: "||own.example^"));
        await blocker.Ready;
        blocker.Apply(On(own: "||own.example^") with { IsEnabled = false });
        Assert.False(Blocks("https://own.example/x"));
        Assert.Equal(0, blocker.RuleCount);
        blocker.Apply(On(own: "||own.example^"));
        await blocker.Ready;
        Assert.True(Blocks("https://own.example/x"));
    }

    private sealed class FakeSite : HttpMessageHandler
    {
        public Dictionary<string, string> Pages { get; } = [];

        /// <summary>The connection breaks in the middle.</summary>
        public bool IsCut { get; set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var found = Pages.TryGetValue(request.RequestUri!.Segments[^1], out var text);
            var bytes = System.Text.Encoding.UTF8.GetBytes(text ?? "");
            return Task.FromResult(new HttpResponseMessage(found ? HttpStatusCode.OK : HttpStatusCode.NotFound)
            {
                RequestMessage = request,
                Content = IsCut ? new StreamContent(new BrokenStream(bytes[..(bytes.Length / 2)])) : new ByteArrayContent(bytes)
            });
        }
    }

    private sealed class BrokenStream(byte[] start) : MemoryStream(start)
    {
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            Position < Length ? base.ReadAsync(buffer, cancellationToken) : throw new IOException("The connection broke");
    }
}
