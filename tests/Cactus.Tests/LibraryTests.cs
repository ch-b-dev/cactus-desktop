using System.Globalization;
using System.Text;
using Cactus.Browser;
using Cactus.Core.Library;
using Cactus.Core.Storage;
using Cactus.Core.Tabs;
using Cactus.Desktop;
using Cactus.Desktop.ViewModels;
using Microsoft.Data.Sqlite;

namespace Cactus.Tests;

public sealed class LibraryTests : IDisposable
{
    private const long Now = 1_800_000_000_000;

    private readonly string folder = Directory.CreateTempSubdirectory("cactus-library-").FullName;
    private string File => Path.Combine(folder, "browser.db");

    public void Dispose() => Directory.Delete(folder, recursive: true);

    private Task<LibraryService> LoadAsync() => LibraryService.LoadAsync(BrowserDatabase.Open(File));

    // Bookmarks

    [Fact]
    public async Task BookmarksAndFoldersSurviveARestart()
    {
        var library = await LoadAsync();
        var state = library.Bookmarks.AddFolder("Work", null, out var work).AddFolder("Inside", work.Id, out var inside);
        library.SetBookmarks(state);
        state = state.Put(new Bookmark("https://a.example/", "A", 1, inside.Id)).Put(new Bookmark("https://b.example/", "", 2));
        library.SetBookmarks(state);
        await library.FlushAsync();
        var loaded = (await LoadAsync()).Bookmarks;
        Assert.Equal(["Inside", "Work"], loaded.Folders.Values.Select(item => item.Name).Order());
        Assert.Equal(work.Id, loaded.FindFolder(inside.Id)?.ParentId);
        Assert.Equal(new Bookmark("https://a.example/", "A", 1, inside.Id), loaded.Find("https://a.example/"));
        Assert.Equal("b.example", loaded.Find("https://b.example/")?.Name);
        Assert.Equal(1, loaded.CountIn(work.Id));
    }

    [Fact]
    public void RemovingAFolderRemovesWhatIsInIt()
    {
        var state = BookmarkState.Empty.AddFolder("Work", null, out var work).AddFolder("Inside", work.Id, out var inside)
            .Put(new Bookmark("https://a.example/", "A", 1, inside.Id)).Put(new Bookmark("https://b.example/", "B", 2));
        state = state.RemoveFolder(work.Id);
        Assert.Empty(state.Folders);
        Assert.Equal(["https://b.example/"], state.Bookmarks.Keys);
    }

    [Fact]
    public void BrokenFoldersNeverHideABookmark()
    {
        // 1 and 2 are inside each other, 3 is in a folder that doesn't exist
        var state = BookmarkState.Create(
            [new Bookmark("https://a.example/", "", 1, 2), new Bookmark("https://b.example/", "", 1, 9)],
            [new BookmarkFolder(1, "One", 2), new BookmarkFolder(2, "Two", 1), new BookmarkFolder(3, "Three", 9)]);
        Assert.Equal(3, state.Tree().Count());
        Assert.Single(state.BookmarksIn(null));
        Assert.Equal(1, state.FoldersIn(null).Sum(top => state.CountIn(top.Id)));
    }

    [Fact]
    public async Task RemovingCanBeUndone()
    {
        var library = await LibraryService.LoadAsync(null);
        library.SetBookmarks(BookmarkState.Empty.AddFolder("Work", null, out var work).Put(new Bookmark("https://a.example/", "A", 1, work.Id)));
        Notice? notice = null;
        using var bookmarks = new BookmarksViewModel(library, (_, _) => { }, shown => notice = shown, new SiteIcons());
        bookmarks.Remove(bookmarks.Rows[0]);
        Assert.Empty(library.Bookmarks.Bookmarks);
        library.SetBookmarks(library.Bookmarks.Put(new Bookmark("https://later.example/", "Later", 2)));
        notice!.Action!();
        Assert.Equal(work.Id, library.Bookmarks.Find("https://a.example/")?.FolderId);
        Assert.NotNull(library.Bookmarks.Find("https://later.example/"));
    }

    [Fact]
    public async Task TheEditorRenamesAndMoves()
    {
        var library = await LibraryService.LoadAsync(null);
        library.SetBookmarks(BookmarkState.Empty.AddFolder("Work", null, out var work).Put(new Bookmark("https://a.example/", "", 1)));
        using var bookmarks = new BookmarksViewModel(library, (_, _) => { }, _ => { }, new SiteIcons());
        var editor = bookmarks.Edit(bookmarks.Rows.Single(row => !row.IsFolder));
        editor.Folder = editor.Folders.Single(choice => choice.Id == work.Id);
        editor.Apply();
        Assert.Equal(new Bookmark("https://a.example/", "", 1, work.Id), library.Bookmarks.Find("https://a.example/"));
        bookmarks.Open(bookmarks.Rows[0], inNewTab: false);
        Assert.Equal("Work", bookmarks.FolderPath);
        var renamed = bookmarks.AddFolder();
        renamed.Name = "  Inside ";
        renamed.Apply();
        Assert.Equal(["Inside", "a.example"], bookmarks.Rows.Select(row => row.Name));
        bookmarks.SearchText = "EXAMPLE";
        Assert.Single(bookmarks.Rows);
        bookmarks.SearchText = "";
        library.SetBookmarks(BookmarkState.Empty);
        Assert.Null(bookmarks.FolderPath);
        Assert.NotNull(bookmarks.EmptyText);
    }

    private static string Order(BookmarkState state, long? folder = null) =>
        string.Join(" ", state.BarOrder(folder).Select(entry => entry.Folder?.Name ?? entry.Bookmark!.Title));

    [Fact]
    public async Task TheBarKeepsTheOrderOfTheUser()
    {
        var library = await LoadAsync();
        var state = BookmarkState.Empty.AddFolder("Work", null, out var work).AddFolder("Art", null, out _)
            .Put(new Bookmark("https://a/", "a", 1)).Put(new Bookmark("https://b/", "b", 2)).Put(new Bookmark("https://c/", "c", 3));
        Assert.Equal("Art Work a b c", Order(state));
        BookmarkEntry Entry(string name) => state.BarOrder(null).Single(entry => (entry.Folder?.Name ?? entry.Bookmark!.Title) == name);
        state = state.MoveBefore(Entry("c"), Entry("Art"));
        state = state.MoveBefore(Entry("Art"), null);
        Assert.Equal("c Work a b Art", Order(state));
        // On itself, nothing changes
        Assert.Same(state, state.MoveBefore(Entry("a"), Entry("a")));
        // What is new comes to the end, and a new name keeps the place
        state = state.Put(new Bookmark("https://d/", "d", 0)).RenameFolder(work.Id, "Job");
        Assert.Equal("c Job a b Art d", Order(state));
        library.SetBookmarks(state);
        await library.FlushAsync();
        Assert.Equal("c Job a b Art d", Order((await LoadAsync()).Bookmarks));
    }

    [Fact]
    public void ThingsCanBeDroppedIntoAFolderButNeverIntoItself()
    {
        var state = BookmarkState.Empty.AddFolder("Work", null, out var work).AddFolder("Inside", work.Id, out var inside).AddFolder("Art", null, out var art)
            .Put(new Bookmark("https://a/", "a", 1, null, 0));
        state = state.MoveInto(new BookmarkEntry(null, state.Find("https://a/")), work.Id);
        Assert.Equal(new Bookmark("https://a/", "a", 1, work.Id), state.Find("https://a/"));
        state = state.MoveInto(new BookmarkEntry(art, null), inside.Id);
        Assert.Equal(inside.Id, state.FindFolder(art.Id)?.ParentId);
        Assert.Same(state, state.MoveInto(new BookmarkEntry(work, null), inside.Id));
        Assert.Same(state, state.MoveInto(new BookmarkEntry(work, null), work.Id));
        Assert.Same(state, state.MoveInto(new BookmarkEntry(work, null), 99));
    }

    [Fact]
    public async Task BookmarksOfAnOlderVersionStay()
    {
        BrowserDatabase.Open(File).SaveBookmarks(BookmarkState.Empty.AddFolder("Work", null, out var work).Put(new Bookmark("https://a/", "a", 1, work.Id)));
        using (var db = new SqliteConnection($"Data Source={File};Pooling=False"))
        {
            db.Open();
            using var command = db.CreateCommand();
            // As versions up to 0.7.6 made it
            command.CommandText = "ALTER TABLE bookmarks DROP COLUMN position; ALTER TABLE bookmark_folders DROP COLUMN position; PRAGMA user_version = 2";
            command.ExecuteNonQuery();
        }
        var loaded = (await LoadAsync()).Bookmarks;
        Assert.Equal(new Bookmark("https://a/", "a", 1, work.Id), loaded.Find("https://a/"));
        Assert.Equal("Work", Order(loaded));
    }

    [Fact]
    public async Task ABookmarkWithoutANameIsOnlyItsIcon()
    {
        var library = await LibraryService.LoadAsync(null);
        using var bookmarks = new BookmarksViewModel(library, (_, _) => { }, _ => { }, new SiteIcons());
        // A page without a title still gets a name
        var editor = bookmarks.EditPage("https://a.example/", "");
        Assert.Equal("a.example", editor.Name);
        Assert.True(bookmarks.BarRows[0].HasBarName);
        editor.Name = " ";
        editor.Apply();
        Assert.False(bookmarks.BarRows[0].HasBarName);
        // Lists, menus and screen readers still say what it is
        Assert.Equal("a.example", bookmarks.BarRows[0].Name);
        // Looking at it doesn't give it a name
        editor = bookmarks.Edit(bookmarks.Rows[0]);
        Assert.Equal("", editor.Name);
        editor.Apply();
        Assert.False(bookmarks.BarRows[0].HasBarName);
    }

    [Fact]
    public async Task TheEditorChangesTheAddress()
    {
        var library = await LibraryService.LoadAsync(null);
        library.SetBookmarks(BookmarkState.Empty.Put(new Bookmark("https://a.example/", "A", 1)).Put(new Bookmark("https://b.example/", "B", 2)));
        var notices = new List<Notice>();
        using var bookmarks = new BookmarksViewModel(library, (_, _) => { }, notices.Add, new SiteIcons());
        void Change(string url, string address)
        {
            var editor = bookmarks.Edit(bookmarks.Rows.Single(row => row.Bookmark!.Url == url));
            editor.Address = address;
            editor.Apply();
        }

        Change("https://a.example/", " c.example/page ");
        Assert.Equal(new Bookmark("https://c.example/page", "A", 1), library.Bookmarks.Find("https://c.example/page"));
        Assert.Null(library.Bookmarks.Find("https://a.example/"));
        Assert.Empty(notices);
        // Neither nonsense nor the address of another bookmark loses anything
        Change("https://c.example/page", "javascript:alert(1)");
        Change("https://c.example/page", "https://b.example/");
        Assert.Equal(2, notices.Count);
        Assert.Equal(["A", "B"], library.Bookmarks.Bookmarks.Values.Select(item => item.Title).Order());
        Assert.NotNull(library.Bookmarks.Find("https://c.example/page"));
    }

    [Fact]
    public async Task TheBarShowsTheTopAndKeepsItsPlaces()
    {
        var library = await LibraryService.LoadAsync(null);
        using var bookmarks = new BookmarksViewModel(library, (_, _) => { }, _ => { }, new SiteIcons());
        Assert.True(bookmarks.IsBarEmpty);
        library.SetBookmarks(BookmarkState.Empty.AddFolder("Work", null, out var work)
            .Put(new Bookmark("https://old.example/", "Old", 1)).Put(new Bookmark("https://new.example/", "New", 2))
            .Put(new Bookmark("https://inside.example/", "Inside", 3, work.Id)));
        Assert.Equal(["Work", "Old", "New"], bookmarks.BarRows.Select(row => row.Name));
        Assert.Equal(["Inside"], bookmarks.RowsIn(work.Id).Select(row => row.Name));
        // The list opening a folder, or a change inside one, doesn't touch the bar
        var shown = bookmarks.BarRows;
        bookmarks.Open(bookmarks.Rows[0], inNewTab: false);
        library.SetBookmarks(library.Bookmarks.Put(new Bookmark("https://other.example/", "", 4, work.Id)));
        Assert.Same(shown, bookmarks.BarRows);
        bookmarks.AddFolder(null);
        Assert.Equal(["New folder", "Work", "Old", "New"], bookmarks.BarRows.Select(row => row.Name));
    }

    [Fact]
    public async Task TheBarStaysSmallWithManyBookmarks()
    {
        var library = await LibraryService.LoadAsync(null);
        library.SetBookmarks(BookmarkState.Create(Enumerable.Range(1, 500).Select(i => new Bookmark($"https://{i}.example/", "", i)), []));
        using var bookmarks = new BookmarksViewModel(library, (_, _) => { }, _ => { }, new SiteIcons());
        Assert.Equal(100, bookmarks.BarRows.Count);
        Assert.Equal(500, bookmarks.RowsIn(null).Count);
    }

    // The bookmarks file. The first example is the same as in the tests of Cactus for Android.

    private const string Chrome =
        """
        <!DOCTYPE NETSCAPE-Bookmark-file-1>
        <!-- This is an automatically generated file. -->
        <TITLE>Bookmarks</TITLE>
        <DL><p>
            <DT><H3 ADD_DATE="1600000000" PERSONAL_TOOLBAR_FOLDER="true">Bookmarks bar</H3>
            <DL><p>
                <DT><A HREF="https://example.com/?a=1&amp;b=2" ADD_DATE="1700000000" ICON="data:image/png;base64,AAA=">Tom &amp; J&#39;s</A>
                <DT><A HREF="javascript:alert(1)">Script</A>
                <DT><A HREF="https://example.com/?a=1&amp;b=2">Again</A>
                <DT><H3>Empty</H3>
                <DL><p>
                </DL><p>
            </DL><p>
            <DT><a href="http://مثال.example/">موقع</a>
        </DL><p>
        """;

    [Fact]
    public void ReadsTheFileOfOtherBrowsers()
    {
        var (state, added) = BookmarkFile.Import(BookmarkState.Empty, Chrome, Now)!.Value;
        Assert.Equal(2, added);
        var bar = Assert.Single(state.Folders.Values);
        Assert.Equal("Bookmarks bar", bar.Name);
        Assert.Equal(new Bookmark("https://example.com/?a=1&b=2", "Tom & J's", 1_700_000_000_000, bar.Id), state.Find("https://example.com/?a=1&b=2"));
        Assert.Equal(new Bookmark("http://مثال.example/", "موقع", Now), state.Find("http://مثال.example/"));
        // A second time changes nothing
        Assert.Equal((state, 0), BookmarkFile.Import(state, Chrome, Now));
    }

    [Fact]
    public void ReadsWhatItWrites()
    {
        var state = BookmarkState.Empty.AddFolder("A & \"B\"", null, out var outer).AddFolder("<C>", outer.Id, out var inner)
            .Put(new Bookmark("https://example.com/?q=\"a\"&b", "<b>\"Hi\" &amp; bye</b>", 1_700_000_000_000, inner.Id))
            .Put(new Bookmark("https://top.example/", "Top", 1_600_000_000_000));
        var read = BookmarkFile.Import(BookmarkState.Empty, BookmarkFile.Export(state), Now)!.Value.State;
        Assert.Equal(state.Bookmarks.Values.Select(item => item with { FolderId = null }).ToHashSet(), read.Bookmarks.Values.Select(item => item with { FolderId = null }).ToHashSet());
        Assert.Equal(["A & \"B\"", "<C>"], read.Tree().Select(entry => entry.Folder.Name));
        Assert.Equal("<C>", read.FindFolder(read.Find("https://example.com/?q=\"a\"&b")!.FolderId)?.Name);
    }

    [Theory]
    [InlineData("")]
    [InlineData("<html><a href=\"https://example.com\">x</a></html>")]
    public void RefusesOtherFiles(string html) => Assert.Null(BookmarkFile.Import(BookmarkState.Empty, html, Now));

    // History

    [Fact]
    public async Task HistoryCountsVisitsAndFindsText()
    {
        var library = await LoadAsync();
        library.AddVisit("https://a.example/", "First", 1);
        library.AddVisit("https://b.example/100%25_sure", "100%", 2);
        library.AddVisit("https://a.example/", "", 3);
        Assert.Equal(
            [new HistoryEntry("https://a.example/", "First", 3, 2), new HistoryEntry("https://b.example/100%25_sure", "100%", 2, 1)],
            await library.SearchHistoryAsync("", 10));
        Assert.Equal(["100%"], (await library.SearchHistoryAsync("0%", 10)).Select(entry => entry.Title));
        Assert.Empty(await library.SearchHistoryAsync("a_e", 10));
        library.SetTitle("https://a.example/", "New");
        Assert.Equal(["New"], (await library.SearchHistoryAsync("A.EXAMPLE", 10)).Select(entry => entry.Title));
        library.ClearHistory(3);
        Assert.Equal("100%", Assert.Single(await library.SearchHistoryAsync("", 10)).Title);
        library.DeleteVisit("https://b.example/100%25_sure");
        Assert.Empty(await library.SearchHistoryAsync("", 10));
    }

    [Fact]
    public async Task ClearedHistoryIsNotLeftInTheFile()
    {
        var library = await LoadAsync();
        for (var i = 0; i < 50; i++) library.AddVisit($"https://secret-page.example/{i}", "secret title", i);
        await library.FlushAsync();
        Assert.Contains("secret-page", AllBytes());
        library.ClearHistory(0);
        await library.FlushAsync();
        Assert.DoesNotContain("secret", AllBytes());

        string AllBytes() => string.Concat(Directory.GetFiles(folder).Select(file => Encoding.Latin1.GetString(System.IO.File.ReadAllBytes(file))));
    }

    [Fact]
    public async Task HistoryIsShownByDay()
    {
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        var library = await LoadAsync();
        var clock = new FixedClock(new DateTimeOffset(2026, 12, 30, 0, 30, 0, TimeSpan.Zero));
        long At(double hours) => clock.GetUtcNow().AddHours(-hours).ToUnixTimeMilliseconds();
        library.AddVisit("https://today.example/", "", At(0.1));
        library.AddVisit("https://yesterday.example/", "", At(0.8));
        library.AddVisit("https://older.example/", "", At(49));
        var cleared = new List<DateTime>();
        using var history = new HistoryViewModel(library, (_, _) => { }, since =>
        {
            cleared.Add(since);
            return Task.CompletedTask;
        }, clock);
        Assert.Empty(history.Rows);
        history.IsShown = true;
        await history.RefreshAsync();
        Assert.Equal(["Today", "today.example", "Yesterday", "yesterday.example", "Sunday, 27 December 2026", "older.example"],
            history.Rows.Select(row => row is HistoryDay day ? day.Name : ((HistoryRow)row).Name));
        await history.ClearAsync(HistoryRange.Today);
        Assert.Equal(2, (await library.SearchHistoryAsync("", 10)).Length);
        await history.ClearAsync(HistoryRange.LastHour);
        Assert.Equal("https://older.example/", Assert.Single(await library.SearchHistoryAsync("", 10)).Url);
        await history.ClearAsync(HistoryRange.Everything);
        await history.RefreshAsync();
        Assert.NotNull(history.EmptyText);
        Assert.Equal(3, cleared.Count);
    }

    // Downloads

    [Fact]
    public async Task DownloadsThatWereRunningDidNotFinish()
    {
        var library = await LoadAsync();
        library.SaveDownload(new Download(1, "https://a.example/a.zip", @"C:\a.zip", DownloadState.Done, 5, 5, 1));
        library.SaveDownload(new Download(2, "https://a.example/b.zip", @"C:\b.zip", DownloadState.Running, 5, 9, 2));
        library.SaveDownload(new Download(3, "https://a.example/c.zip", @"C:\c.zip", DownloadState.Done, 5, 5, 3, IsPrivate: true));
        await library.FlushAsync();
        library = await LoadAsync();
        Assert.Equal([(2L, DownloadState.Failed), (1L, DownloadState.Done)], library.SavedDownloads.Select(item => (item.Id, item.State)));

        var downloads = new DownloadService(library);
        var visited = new List<string>();
        using var list = new DownloadsViewModel(downloads, isPrivate: false, url =>
        {
            visited.Add(url);
            return true;
        }, () => { }, _ => { });
        using var privateList = new DownloadsViewModel(downloads, isPrivate: true, _ => true, () => { }, _ => { });
        Assert.True(privateList.IsEmpty);
        Assert.False(list.IsButtonShown);
        Assert.True(list.Rows[0].CanTryAgain);
        list.TryAgainCommand.Execute(list.Rows[0]);
        Assert.Equal(["https://a.example/b.zip"], visited);
        list.RemoveEndedCommand.Execute(null);
        Assert.True(list.IsEmpty);
        await library.FlushAsync();
        Assert.Empty((await LoadAsync()).SavedDownloads);
    }

    [Theory]
    [InlineData("setup.exe", true)]
    [InlineData("SETUP.EXE", true)]
    [InlineData("invoice.pdf.js", true)]
    [InlineData("shortcut.lnk", true)]
    [InlineData("tool.exe. ", true)]
    [InlineData("photo.jpg", false)]
    [InlineData("exe", false)]
    public void ProgramsAreRecognized(string name, bool isProgram) =>
        Assert.Equal(isProgram, new Download(1, "", @"C:\Downloads\" + name, DownloadState.Done, 0, 0, 0).IsProgram);

    [Theory]
    [InlineData(0, "0 bytes")]
    [InlineData(1536, "1.5 KB")]
    [InlineData(1023 * 1024, "1 MB")]
    [InlineData(52_428_800, "50 MB")]
    [InlineData(5_368_709_120, "5 GB")]
    public void SizesAreEasyToRead(long bytes, string text)
    {
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        Assert.Equal(text, FileSize.ToText(bytes));
    }

    // The file of version 0.3.0

    [Fact]
    public async Task ADatabaseFromVersion1KeepsItsTabs()
    {
        await using (var db = new SqliteConnection($"Data Source={File};Pooling=False"))
        {
            await db.OpenAsync(TestContext.Current.CancellationToken);
            var command = db.CreateCommand();
            command.CommandText =
                """
                PRAGMA journal_mode = WAL;
                CREATE TABLE tabs (
                    id INTEGER NOT NULL PRIMARY KEY, url TEXT NOT NULL, title TEXT NOT NULL, parentId INTEGER,
                    position INTEGER NOT NULL, selected INTEGER NOT NULL, groupId INTEGER, windowId INTEGER NOT NULL);
                CREATE TABLE tab_groups (
                    id INTEGER NOT NULL PRIMARY KEY, name TEXT NOT NULL, color INTEGER NOT NULL,
                    collapsed INTEGER NOT NULL, windowId INTEGER NOT NULL);
                INSERT INTO tabs VALUES (5, 'https://kept.example/', 'Kept', NULL, 0, 1, NULL, 4);
                PRAGMA user_version = 1;
                """;
            await command.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
        }
        var library = await LoadAsync();
        library.AddVisit("https://a.example/", "A", 1);
        Assert.Single(await library.SearchHistoryAsync("", 10));
        var window = Assert.Single(BrowserDatabase.Open(File).LoadWindows());
        Assert.Equal(new TabInfo(5, "https://kept.example/", "Kept", null, null), Assert.Single(window.Tabs.Tabs));
    }

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
    }
}
