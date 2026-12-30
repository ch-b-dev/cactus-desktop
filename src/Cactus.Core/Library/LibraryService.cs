using System.Collections.Immutable;
using Cactus.Core.Storage;

namespace Cactus.Core.Library;

/// <summary>
/// Bookmarks, history and the list of downloads, shared by all windows. Reading and writing runs in the
/// background, one after the other. The events come on the thread that made the change.
/// </summary>
public sealed class LibraryService
{
    private readonly Lock gate = new();
    private readonly BrowserDatabase? database;
    private Task last = Task.CompletedTask;

    private LibraryService(BrowserDatabase? database, BookmarkState bookmarks, ImmutableArray<Download> downloads)
    {
        this.database = database;
        Bookmarks = bookmarks;
        SavedDownloads = downloads;
    }

    public BookmarkState Bookmarks { get; private set; }

    /// <summary>The downloads as they were at the start, newest first.</summary>
    public ImmutableArray<Download> SavedDownloads { get; }

    public event EventHandler? BookmarksChanged;
    public event EventHandler? HistoryChanged;

    /// <summary>Something can't be saved or read. It can come from any thread.</summary>
    public event EventHandler? Failed;

    /// <param name="database">Null when it can't be used. Then everything only stays until the app ends.</param>
    public static Task<LibraryService> LoadAsync(BrowserDatabase? database) => Task.Run(() =>
    {
        if (database is null) return new LibraryService(null, BookmarkState.Empty, []);
        try
        {
            return new LibraryService(database, database.LoadBookmarks(), database.LoadDownloads());
        }
        catch (Exception e) when (BrowserDatabase.IsStorageProblem(e))
        {
            // Without a database nothing is written over what couldn't be read
            return new LibraryService(null, BookmarkState.Empty, []);
        }
    });

    public bool IsAvailable => database is not null;

    public void SetBookmarks(BookmarkState bookmarks)
    {
        if (bookmarks == Bookmarks) return;
        Bookmarks = bookmarks;
        // Writes the newest state, so many quick changes only cost one real write
        Enqueue(db =>
        {
            if (bookmarks == Bookmarks) db.SaveBookmarks(bookmarks);
        });
        BookmarksChanged?.Invoke(this, EventArgs.Empty);
    }

    public void AddVisit(string url, string title, long time) => ChangeHistory(db => db.AddVisit(url, title, time));

    public void SetTitle(string url, string title) => ChangeHistory(db => db.SetTitle(url, title));

    public void DeleteVisit(string url) => ChangeHistory(db => db.DeleteVisit(url));

    /// <param name="since">In milliseconds since 1970. 0 deletes everything.</param>
    public void ClearHistory(long since) => ChangeHistory(db => db.ClearHistory(since));

    /// <summary>What matches, newest first. It includes all changes that were made before.</summary>
    public async Task<ImmutableArray<HistoryEntry>> SearchHistoryAsync(string text, int limit)
    {
        ImmutableArray<HistoryEntry> found = [];
        await Enqueue(db => found = db.SearchHistory(text, limit));
        return found;
    }

    public void SaveDownload(Download download)
    {
        if (!download.IsPrivate) Enqueue(db => db.SaveDownload(download));
    }

    public void DeleteDownload(long id) => Enqueue(db => db.DeleteDownload(id));

    /// <summary>Waits until everything is written.</summary>
    public Task FlushAsync()
    {
        lock (gate) return last;
    }

    private void ChangeHistory(Action<BrowserDatabase> change)
    {
        Enqueue(change);
        HistoryChanged?.Invoke(this, EventArgs.Empty);
    }

    private Task Enqueue(Action<BrowserDatabase> work)
    {
        if (database is null) return Task.CompletedTask;
        lock (gate) return last = RunAsync(last, work, database);
    }

    private async Task RunAsync(Task previous, Action<BrowserDatabase> work, BrowserDatabase db)
    {
        await previous.ConfigureAwait(ConfigureAwaitOptions.ForceYielding);
        try
        {
            work(db);
        }
        catch (Exception e) when (BrowserDatabase.IsStorageProblem(e))
        {
            Failed?.Invoke(this, EventArgs.Empty);
        }
    }
}
