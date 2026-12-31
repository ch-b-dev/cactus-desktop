using Cactus.Core;
using Cactus.Core.Library;
using Cactus.Core.Storage;
using Cactus.Desktop.ViewModels;

namespace Cactus.Tests;

public sealed class CommandBoxTests : IDisposable
{
    private readonly string folder = Directory.CreateTempSubdirectory("cactus-commands-").FullName;
    private readonly List<string> done = [];

    private LibraryService? library;

    public void Dispose()
    {
        // The last visits are still being written
        library?.FlushAsync().Wait();
        Directory.Delete(folder, recursive: true);
    }

    private async Task<CommandBoxViewModel> MakeAsync(bool isPrivate = false)
    {
        library = await LibraryService.LoadAsync(BrowserDatabase.Open(Path.Combine(folder, "browser.db")));
        library.SetBookmarks(BookmarkState.Empty.Put(new Bookmark("https://news.example/", "Morning news", 1)));
        library.AddVisit("https://news.example/", "Morning news", 1);
        library.AddVisit("https://old.example/news", "Old news", 2);
        var settings = new SettingsService(new SettingsStore(Path.Combine(folder, "settings.json")), new AppSettings());
        return new CommandBoxViewModel(library, settings, isPrivate, () =>
        [
            new CommandItem(CommandKind.Tab, "World news today", "world.example", () => done.Add("tab")),
            new CommandItem(CommandKind.Tab, "Mail", "mail.example", () => done.Add("mail")),
            new CommandItem(CommandKind.Command, "Settings", "Ctrl+,", () => done.Add("settings"), "theme")
        ], url => done.Add(url));
    }

    private static string Shown(CommandBoxViewModel box) => string.Join(" | ", box.Items.Select(item => $"{item.Kind}: {item.Title}"));

    [Fact]
    public async Task ItFindsTabsPagesAndCommands()
    {
        var box = await MakeAsync();
        box.Open();
        Assert.Equal("Tab: World news today | Tab: Mail | Command: Settings", Shown(box));
        await box.FindAsync("news");
        // A bookmarked page isn't shown a second time
        Assert.Equal("Tab: World news today | Bookmark: Morning news | History: Old news | Search: Search for news", Shown(box));
        await box.FindAsync("news wor");
        Assert.Equal("Tab: World news today | Search: Search for news wor", Shown(box));
        await box.FindAsync("THEME");
        Assert.Equal("Command: Settings", Shown(box).Split(" | ")[0]);
        box.RunCommand.Execute(null);
        Assert.Equal(["settings"], done);
        Assert.False(box.IsOpen);
    }

    [Fact]
    public async Task AnAddressComesFirst()
    {
        var box = await MakeAsync();
        box.Open();
        await box.FindAsync("mail.example");
        Assert.Equal("Open mail.example", box.Items[0].Title);
        box.Move(1);
        Assert.Equal("Mail", box.Selected?.Title);
        box.Move(-2);
        Assert.Same(box.Items[^1], box.Selected);
        box.Move(1);
        box.RunCommand.Execute(null);
        Assert.Equal(["https://mail.example/"], done.Select(url => url.TrimEnd('/') + "/"));
    }

    [Fact]
    public async Task PrivateWindowsShowNoHistory()
    {
        var box = await MakeAsync(isPrivate: true);
        box.Open();
        await box.FindAsync("news");
        Assert.DoesNotContain(box.Items, item => item.Kind == CommandKind.History);
    }

    [Fact]
    public async Task AClosedBoxStaysEmpty()
    {
        var box = await MakeAsync();
        box.Open();
        var finding = box.FindAsync("news");
        box.Close();
        await finding;
        Assert.Empty(box.Items);
    }
}
