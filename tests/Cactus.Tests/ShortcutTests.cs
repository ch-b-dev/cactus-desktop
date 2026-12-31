using System.Net.Http;
using System.Text;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Cactus.Core;
using Cactus.Core.Library;
using Cactus.Desktop;
using Cactus.Desktop.ViewModels;

namespace Cactus.Tests;

public sealed class ShortcutTests : IAsyncDisposable
{
    private static readonly Shortcut A = new("A", "https://a.example/");
    private static readonly Shortcut B = new("B", "https://b.example/");
    private static readonly Shortcut C = new("C", "https://c.example/");
    private readonly string folder = Directory.CreateTempSubdirectory("cactus-test-").FullName;
    private readonly FakeWeb web = new();
    private readonly List<string> opened = [];
    private readonly List<SettingsService> used = [];
    private Notice? notice;

    public async ValueTask DisposeAsync()
    {
        await Task.WhenAll(used.Select(settings => settings.FlushAsync()));
        Directory.Delete(folder, recursive: true);
    }

    [Fact]
    public void ShortcutsCanBeAddedChangedAndMoved()
    {
        IReadOnlyList<Shortcut> all = [A, B];
        Assert.Equal([A, B, C], Shortcut.Put(all, null, C));
        Assert.Equal([C, B], Shortcut.Put(all, A, C));
        // An address that is there already isn't added twice
        var renamed = B with { Title = "New" };
        Assert.Equal([A, renamed], Shortcut.Put(all, null, renamed));
        Assert.Equal([renamed], Shortcut.Put(all, A, renamed));
        Assert.Equal([B, A], Shortcut.Move(all, A, 1));
        Assert.Same(all, Shortcut.Move(all, A, -1));
        Assert.Same(all, Shortcut.Move(all, B, 1));
        Assert.Same(all, Shortcut.Move(all, C, 1));
    }

    [Fact]
    public async Task ShortcutsAndTheWallpaperAreSaved()
    {
        var store = new SettingsStore(Path.Combine(folder, "settings.json"));
        await store.SaveAsync(new AppSettings { Shortcuts = [A], WallpaperId = "NIGHT" });
        var loaded = await store.LoadAsync();
        Assert.Equal([A], loaded.Shortcuts);
        Assert.Equal("Night", loaded.GetWallpaper().Name);
        await store.SaveAsync(new AppSettings { Shortcuts = [] });
        Assert.Empty((await store.LoadAsync()).Shortcuts);
    }

    [Theory]
    [InlineData("""{"accentColorId":"TEAL"}""", 4)]
    [InlineData("""{"shortcuts":null,"wallpaperId":null}""", 4)]
    [InlineData("""{"shortcuts":[null,{},{"title":"x","url":"javascript:alert(1)"},{"url":"https://a.example/"},{"url":"https://a.example/"}],"wallpaperId":"?"}""", 1)]
    public async Task OldAndDamagedSettingsWork(string json, int count)
    {
        var file = Path.Combine(folder, "settings.json");
        await File.WriteAllTextAsync(file, json, TestContext.Current.CancellationToken);
        var loaded = await new SettingsStore(file).LoadAsync();
        Assert.Equal(count, loaded.Shortcuts.Count);
        Assert.All(loaded.Shortcuts, shortcut => Assert.NotEmpty(shortcut.Name));
        Assert.Equal(Wallpaper.Dunes, loaded.GetWallpaper());
    }

    [Theory]
    [InlineData("https://www.Example.com/a", "example.com")]
    [InlineData("https://m.youtube.com/", "youtube.com")]
    [InlineData("https://www.com/", "www.com")]
    [InlineData("https://m.com/", "m.com")]
    [InlineData("http://192.168.1.1:8080/", "192.168.1.1")]
    [InlineData("http://[::1]/", null)]
    [InlineData("about:blank", null)]
    [InlineData("https://", null)]
    public void PagesOfASiteShareAName(string url, string? site) => Assert.Equal(site, SiteName.KeyOf(url));

    [Fact]
    public void EveryWallpaperIsCompleteAndReadable()
    {
        foreach (var scene in Wallpaper.All.Where(wallpaper => wallpaper != Wallpaper.None).SelectMany(wallpaper => new[] { wallpaper.Dark, wallpaper.Light }))
        {
            Assert.NotNull(scene);
            Assert.Equal((3, 3), (scene.Sky.Count, scene.Dunes.Count));
        }
        // The names of shortcuts can lie on everything but the sun
        foreach (var wallpaper in Wallpaper.All)
        {
            foreach (var color in (wallpaper.Dark?.Sky ?? []).Concat(wallpaper.Dark?.Dunes ?? []))
                Assert.True(Rgb.Parse("F1F1F1").ContrastWith(color) >= 4.5, $"{wallpaper.Name}, dark");
            foreach (var color in (wallpaper.Light?.Sky ?? []).Concat(wallpaper.Light?.Dunes ?? []))
                Assert.True(Rgb.Parse("0F0F0F").ContrastWith(color) >= 4.5, $"{wallpaper.Name}, light");
        }
    }

    [Fact]
    public void LogosAreSearchedFromTheLargest() => Assert.Equal(
        ["https://a.example/big.png?x=1&y=2", "https://a.example/touch.png", "https://cdn.example/small.png", "https://a.example/apple-touch-icon.png", "https://a.example/favicon.ico"],
        IconFinder.Candidates("https://a.example/page/", """
            <link rel="stylesheet" href="/style.css"><LINK REL='shortcut icon' HREF=//cdn.example/small.png sizes="16x16">
            <link rel="icon" type="image/svg+xml" href="/logo"><link rel="icon" href="/logo.svg">
            <link rel="apple-touch-icon" href="/touch.png"><link rel="icon" sizes="192x192" href="/big.png?x=1&amp;y=2">
            <link rel="icon" href="http://a.example/plain.png"><link rel="icon" href="file:///C:/x.png"><link rel="icon" href="data:image/png;base64,AA">
            """));

    [Fact]
    public async Task TheFirstLogoOfAGoodSizeIsTaken()
    {
        web.Answers["https://a.example/"] = Encoding.UTF8.GetBytes("<link rel=icon sizes=32x32 href=/32.png><link rel=icon sizes=64x64 href=/gone.png>");
        web.Answers["https://a.example/32.png"] = [32];
        web.Answers["https://a.example/apple-touch-icon.png"] = [180];
        var finder = new IconFinder(web);
        Assert.Equal([180], await finder.FindAsync("https://a.example/", file => file[0]));
        Assert.DoesNotContain("https://a.example/favicon.ico", web.Asked);
        web.Answers.Remove("https://a.example/apple-touch-icon.png");
        Assert.Equal([32], await finder.FindAsync("https://a.example/", file => file[0]));
        await Assert.ThrowsAsync<HttpRequestException>(() => finder.FindAsync("https://offline.example/", _ => 1));
    }

    [Fact]
    public async Task OnlyLogosOfShortcutsAndBookmarksAreSaved()
    {
        var settings = Settings([A]);
        var library = await LibraryService.LoadAsync(null);
        var icons = new SiteIcons(folder);
        icons.Follow(settings, library);
        icons.Add("https://www.a.example/page", Png(32, Colors.Red));
        icons.Add(B.Url, Png(32, Colors.Blue));
        Assert.Equal(["site-a.example.png"], await SavedAsync(icons));
        library.SetBookmarks(library.Bookmarks.Put(new Bookmark(B.Url, "B", 1)));
        Assert.Equal(["site-a.example.png", "site-b.example.png"], await SavedAsync(icons));

        var later = new SiteIcons(folder);
        await later.LoadAsync();
        Assert.NotNull(later.Get(A.Url));
        settings.Update(current => current with { Shortcuts = [] });
        Assert.Equal(["site-b.example.png"], await SavedAsync(icons));
    }

    [Fact]
    public void BadLogosAreRefused()
    {
        var icons = new SiteIcons();
        icons.Add(A.Url, [1, 2, 3]);
        icons.Add(A.Url, [0x89, 0x50, 0x4E, 0x47, 1, 2, 3]);
        icons.Add(A.Url, Png(4, Colors.Red));
        // Nobody would see it on white
        icons.Add(A.Url, Png(32, Colors.White));
        Assert.Null(icons.Get(A.Url));
        icons.Add(A.Url, Png(300, Colors.Red));
        Assert.Equal(128, ((BitmapSource)icons.Get(A.Url)!).PixelWidth);
        // A smaller one doesn't replace it
        icons.Add(A.Url, Png(16, Colors.Red));
        Assert.Equal(128, ((BitmapSource)icons.Get(A.Url)!).PixelWidth);
    }

    [Fact]
    public async Task NewShortcutsGetTheirLogoFromTheSite()
    {
        web.Answers[B.Url] = [];
        web.Answers["https://b.example/favicon.ico"] = Png(32, Colors.Green);
        var settings = Settings([]);
        var icons = new SiteIcons(folder, new IconFinder(web));
        var arrived = new TaskCompletionSource();
        icons.Changed += (_, _) => arrived.TrySetResult();
        icons.Follow(settings, await LibraryService.LoadAsync(null));
        Assert.Empty(web.Asked);
        settings.Update(current => current with { Shortcuts = [B] });
        await arrived.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        Assert.NotNull(icons.Get(B.Url));
        Assert.All(web.Asked, address => Assert.StartsWith(B.Url, address));
    }

    [Fact]
    public void TheStartPageFollowsTheSettings()
    {
        var settings = Settings([A, B]);
        var icons = new SiteIcons();
        using var model = Model(settings, icons);
        Assert.Equal(["A", "B", "Add shortcut"], model.Rows.Select(row => row.ToString()));
        var second = model.Rows[1];
        icons.Add(A.Url, Png(32, Colors.Red));
        Assert.NotNull(((ShortcutRow)model.Rows[0]).Icon);
        // The others must stay the same objects, or they would lose the focus
        Assert.Same(second, model.Rows[1]);
        model.Move((ShortcutRow)second, -1);
        Assert.Equal([B, A], settings.Current.Shortcuts);
        model.Open((ShortcutRow)model.Rows[0], inNewTab: true);
        Assert.Equal(["https://b.example/ True"], opened);
    }

    [Fact]
    public void ARemovedShortcutCanComeBack()
    {
        var settings = Settings([A, B, C]);
        using var model = Model(settings, new SiteIcons());
        model.Remove(B);
        Assert.Equal([A, C], settings.Current.Shortcuts);
        model.Remove(B);
        notice!.Action!();
        notice.Action();
        Assert.Equal([A, B, C], settings.Current.Shortcuts);
    }

    [Fact]
    public void TheEditorOnlyTakesAddresses()
    {
        var settings = Settings([A]);
        using var model = Model(settings, new SiteIcons());
        var editor = model.Add();
        Assert.False(editor.CanSave || editor.IsKnown);
        editor.Address = "two words";
        Assert.False(editor.CanSave);
        Assert.False(editor.Save());
        editor.Address = " wikipedia.org ";
        Assert.True(editor.Save());
        Assert.Equal(new Shortcut("", "https://wikipedia.org"), settings.Current.Shortcuts[1]);
        Assert.Equal("wikipedia.org", settings.Current.Shortcuts[1].Name);

        editor = model.Edit((ShortcutRow)model.Rows[0]);
        editor.Name = "Changed";
        Assert.True(editor.IsKnown && editor.Save());
        Assert.Equal("Changed", settings.Current.Shortcuts[0].Name);
    }

    [Fact]
    public void APageIsAddedOnce()
    {
        var settings = Settings([]);
        using var model = Model(settings, new SiteIcons());
        model.AddPage(A.Url, new string('x', 100));
        model.AddPage(A.Url, "again");
        Assert.Equal(Shortcut.MaxTitle, Assert.Single(settings.Current.Shortcuts).Title.Length);
        Assert.Contains("already", notice!.Text);
    }

    private SettingsService Settings(IReadOnlyList<Shortcut> shortcuts)
    {
        var settings = new SettingsService(new SettingsStore(Path.Combine(folder, "other", "settings.json")), new AppSettings { Shortcuts = shortcuts });
        used.Add(settings);
        return settings;
    }

    private ShortcutsViewModel Model(SettingsService settings, SiteIcons icons) =>
        new(settings, icons, (url, inNewTab) => opened.Add($"{url} {inNewTab}"), shown => notice = shown);

    private async Task<string[]> SavedAsync(SiteIcons icons)
    {
        await icons.FlushAsync();
        return [.. Directory.GetFiles(folder, "site-*").Select(path => Path.GetFileName(path)).Order()];
    }

    private static byte[] Png(int size, Color color)
    {
        var pixels = new byte[size * size * 4];
        for (var i = 0; i < pixels.Length; i += 4) (pixels[i], pixels[i + 1], pixels[i + 2], pixels[i + 3]) = (color.B, color.G, color.R, 255);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(BitmapSource.Create(size, size, 96, 96, PixelFormats.Bgra32, null, pixels, size * 4)));
        using var file = new MemoryStream();
        encoder.Save(file);
        return file.ToArray();
    }
}
