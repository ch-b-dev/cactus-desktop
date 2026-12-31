using System.Collections.Immutable;
using Cactus.Core.Library;
using Cactus.Core.Tabs;
using Microsoft.Data.Sqlite;

namespace Cactus.Core.Storage;

/// <summary>The tabs of one window as they were saved.</summary>
public sealed record SavedWindow(long Id, TabState Tabs);

/// <summary>
/// The SQLite file of the browser. The tables and columns are named as in Cactus for Android, plus what only the
/// desktop has. Every call works on the disk, so don't make them on the interface thread.
/// </summary>
public sealed class BrowserDatabase
{
    private const int Version = 3;
    private const int Corrupt = 11;
    private const int NotADatabase = 26;
    private readonly string connection;

    private const string TabTables =
        """
        CREATE TABLE tabs (
            id INTEGER NOT NULL PRIMARY KEY, url TEXT NOT NULL, title TEXT NOT NULL, parentId INTEGER,
            position INTEGER NOT NULL, selected INTEGER NOT NULL, groupId INTEGER, windowId INTEGER NOT NULL);
        CREATE TABLE tab_groups (
            id INTEGER NOT NULL PRIMARY KEY, name TEXT NOT NULL, color INTEGER NOT NULL,
            collapsed INTEGER NOT NULL, windowId INTEGER NOT NULL);
        """;

    private const string LibraryTables =
        """
        CREATE TABLE history (url TEXT NOT NULL PRIMARY KEY, title TEXT NOT NULL, lastVisited INTEGER NOT NULL, visits INTEGER NOT NULL);
        CREATE INDEX index_history_lastVisited ON history (lastVisited);
        CREATE TABLE bookmarks (url TEXT NOT NULL PRIMARY KEY, title TEXT NOT NULL, added INTEGER NOT NULL, folderId INTEGER);
        CREATE TABLE bookmark_folders (id INTEGER NOT NULL PRIMARY KEY, name TEXT NOT NULL, parentId INTEGER);
        CREATE TABLE downloads (
            id INTEGER NOT NULL PRIMARY KEY, url TEXT NOT NULL, path TEXT NOT NULL, state INTEGER NOT NULL,
            received INTEGER NOT NULL, total INTEGER NOT NULL, started INTEGER NOT NULL);
        """;

    // The order of the bookmarks bar, which only the desktop has
    private const string Positions =
        """
        ALTER TABLE bookmarks ADD COLUMN position INTEGER;
        ALTER TABLE bookmark_folders ADD COLUMN position INTEGER;
        """;

    private BrowserDatabase(string path) => connection = new SqliteConnectionStringBuilder
    {
        DataSource = path,
        // So the file is free as soon as nobody uses it
        Pooling = false
    }.ToString();

    /// <summary>Opens the file or makes a new one. A damaged file is kept under another name.</summary>
    /// <exception cref="SqliteException">The file can't be used, for example because a newer Cactus made it.</exception>
    public static BrowserDatabase Open(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        var database = new BrowserDatabase(path);
        try
        {
            database.Prepare();
        }
        catch (SqliteException e) when (e.SqliteErrorCode is Corrupt or NotADatabase)
        {
            File.Move(path, path + ".damaged", overwrite: true);
            // They belong to the damaged file and would damage the new one
            File.Delete(path + "-wal");
            File.Delete(path + "-shm");
            database.Prepare();
        }
        return database;
    }

    public ImmutableArray<SavedWindow> LoadWindows()
    {
        using var db = Connect();
        var groups = Read(db, "SELECT windowId, id, name, color, collapsed FROM tab_groups ORDER BY id", row =>
            (Window: row.GetInt64(0), Group: new TabGroup(row.GetInt64(1), row.GetString(2), row.GetInt32(3), row.GetBoolean(4))));
        var tabs = Read(db, "SELECT windowId, id, url, title, parentId, groupId, selected FROM tabs ORDER BY windowId, position", row =>
            (Window: row.GetInt64(0),
             Tab: new TabInfo(row.GetInt64(1), row.GetString(2), row.GetString(3), Number(row, 4), Number(row, 5)),
             Selected: row.GetBoolean(6)));
        return
        [
            .. tabs.GroupBy(row => row.Window).Select(window => new SavedWindow(window.Key, new TabState(
                [.. window.Select(row => row.Tab)],
                [.. groups.Where(row => row.Window == window.Key).Select(row => row.Group)],
                window.Where(row => row.Selected).Select(row => (long?)row.Tab.Id).FirstOrDefault())))
        ];
    }

    /// <summary>Replaces the saved tabs of these windows, all or nothing. Null removes a window.</summary>
    public void SaveWindows(IReadOnlyDictionary<long, TabState?> windows)
    {
        using var db = Connect();
        using var transaction = db.BeginTransaction();
        foreach (var (id, state) in windows)
        {
            Run(db, "DELETE FROM tabs WHERE windowId = $window", ("$window", id));
            Run(db, "DELETE FROM tab_groups WHERE windowId = $window", ("$window", id));
            if (state is null) continue;
            foreach (var group in state.Groups)
            {
                Run(db, "INSERT INTO tab_groups (id, name, color, collapsed, windowId) VALUES ($id, $name, $color, $collapsed, $window)",
                    ("$id", group.Id), ("$name", group.Name), ("$color", group.Color), ("$collapsed", group.Collapsed), ("$window", id));
            }
            for (var position = 0; position < state.Tabs.Count; position++)
            {
                var tab = state.Tabs[position];
                Run(db,
                    """
                    INSERT INTO tabs (id, url, title, parentId, position, selected, groupId, windowId)
                    VALUES ($id, $url, $title, $parent, $position, $selected, $group, $window)
                    """,
                    ("$id", tab.Id),
                    // Android saves the start page as an empty address
                    ("$url", tab.Url == StartPage.Url ? "" : tab.Url),
                    ("$title", tab.Title), ("$parent", tab.ParentId), ("$position", position),
                    ("$selected", tab.Id == state.SelectedId), ("$group", tab.GroupId), ("$window", id));
            }
        }
        transaction.Commit();
    }

    public BookmarkState LoadBookmarks()
    {
        using var db = Connect();
        return BookmarkState.Create(
            Read(db, "SELECT url, title, added, folderId, position FROM bookmarks", row => new Bookmark(row.GetString(0), row.GetString(1), row.GetInt64(2), Number(row, 3), Number(row, 4))),
            Read(db, "SELECT id, name, parentId, position FROM bookmark_folders", row => new BookmarkFolder(row.GetInt64(0), row.GetString(1), Number(row, 2), Number(row, 3))));
    }

    /// <summary>Replaces all bookmarks and folders, all or nothing.</summary>
    public void SaveBookmarks(BookmarkState state)
    {
        using var db = Connect();
        using var transaction = db.BeginTransaction();
        Run(db, "DELETE FROM bookmarks; DELETE FROM bookmark_folders");
        foreach (var folder in state.Folders.Values)
        {
            Run(db, "INSERT INTO bookmark_folders (id, name, parentId, position) VALUES ($id, $name, $parent, $position)",
                ("$id", folder.Id), ("$name", folder.Name), ("$parent", folder.ParentId), ("$position", folder.Position));
        }
        foreach (var bookmark in state.Bookmarks.Values)
        {
            Run(db, "INSERT INTO bookmarks (url, title, added, folderId, position) VALUES ($url, $title, $added, $folder, $position)",
                ("$url", bookmark.Url), ("$title", bookmark.Title), ("$added", bookmark.Added), ("$folder", bookmark.FolderId), ("$position", bookmark.Position));
        }
        transaction.Commit();
    }

    public void AddVisit(string url, string title, long time)
    {
        using var db = Connect();
        Run(db,
            """
            INSERT INTO history (url, title, lastVisited, visits) VALUES ($url, $title, $time, 1)
            ON CONFLICT (url) DO UPDATE SET lastVisited = $time, visits = visits + 1,
                title = CASE WHEN $title = '' THEN title ELSE $title END
            """,
            ("$url", url), ("$title", title), ("$time", time));
    }

    public void SetTitle(string url, string title)
    {
        using var db = Connect();
        Run(db, "UPDATE history SET title = $title WHERE url = $url", ("$url", url), ("$title", title));
    }

    public ImmutableArray<HistoryEntry> SearchHistory(string text, int limit)
    {
        using var db = Connect();
        return
        [
            .. Read(db,
                """
                SELECT url, title, lastVisited, visits FROM history
                WHERE url LIKE $text ESCAPE '\' OR title LIKE $text ESCAPE '\'
                ORDER BY lastVisited DESC LIMIT $limit
                """,
                row => new HistoryEntry(row.GetString(0), row.GetString(1), row.GetInt64(2), row.GetInt32(3)),
                ("$text", LikePattern(text)), ("$limit", limit))
        ];
    }

    public void DeleteVisit(string url)
    {
        using var db = Connect();
        Run(db, "DELETE FROM history WHERE url = $url", ("$url", url));
    }

    public void ClearHistory(long since)
    {
        using var db = Connect();
        Run(db, "DELETE FROM history WHERE lastVisited >= $since", ("$since", since));
    }

    /// <summary>Newest first. What was still running when the app ended didn't finish.</summary>
    public ImmutableArray<Download> LoadDownloads()
    {
        using var db = Connect();
        return
        [
            .. Read(db, "SELECT id, url, path, state, received, total, started FROM downloads ORDER BY id DESC", row =>
                new Download(row.GetInt64(0), row.GetString(1), row.GetString(2), (DownloadState)row.GetInt32(3), row.GetInt64(4), row.GetInt64(5), row.GetInt64(6)))
                .Select(download => download.IsActive ? download with { State = DownloadState.Failed } : download)
        ];
    }

    public void SaveDownload(Download download)
    {
        using var db = Connect();
        Run(db,
            """
            INSERT OR REPLACE INTO downloads (id, url, path, state, received, total, started)
            VALUES ($id, $url, $path, $state, $received, $total, $started)
            """,
            ("$id", download.Id), ("$url", download.Url), ("$path", download.Path), ("$state", (int)download.State),
            ("$received", download.Received), ("$total", download.Total), ("$started", download.Started));
    }

    public void DeleteDownload(long id)
    {
        using var db = Connect();
        Run(db, "DELETE FROM downloads WHERE id = $id", ("$id", id));
    }

    public static bool IsStorageProblem(Exception e) => e is SqliteException or IOException or UnauthorizedAccessException;

    /// <summary>Finds the text anywhere, with the wildcards % and _ taken literally.</summary>
    private static string LikePattern(string text) =>
        "%" + text.Trim().Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_") + "%";

    private void Prepare()
    {
        using var db = Connect();
        // Also finds damage that opening the file doesn't
        if (Read(db, "PRAGMA quick_check(1)", row => row.GetString(0)) is not ["ok"])
            throw new SqliteException("The database is damaged.", Corrupt);
        var version = Read(db, "PRAGMA user_version", row => row.GetInt32(0))[0];
        if (version > Version) throw new SqliteException("A newer version of Cactus made this database.", 1);
        if (version == Version) return;
        Run(db, "PRAGMA journal_mode = WAL");
        using var transaction = db.BeginTransaction();
        if (version < 1) Run(db, TabTables);
        if (version < 2) Run(db, LibraryTables);
        if (version < 3) Run(db, Positions);
        Run(db, $"PRAGMA user_version = {Version}");
        transaction.Commit();
    }

    private SqliteConnection Connect()
    {
        var db = new SqliteConnection(connection);
        db.Open();
        // Deleted history must not stay readable in the file
        Run(db, "PRAGMA secure_delete = ON");
        return db;
    }

    private static long? Number(SqliteDataReader row, int column) => row.IsDBNull(column) ? null : row.GetInt64(column);

    private static List<T> Read<T>(SqliteConnection db, string sql, Func<SqliteDataReader, T> convert, params ReadOnlySpan<(string Name, object? Value)> values)
    {
        using var command = db.CreateCommand();
        command.CommandText = sql;
        foreach (var (name, value) in values) command.Parameters.AddWithValue(name, value ?? DBNull.Value);
        using var reader = command.ExecuteReader();
        var rows = new List<T>();
        while (reader.Read()) rows.Add(convert(reader));
        return rows;
    }

    private static void Run(SqliteConnection db, string sql, params ReadOnlySpan<(string Name, object? Value)> values)
    {
        using var command = db.CreateCommand();
        command.CommandText = sql;
        foreach (var (name, value) in values) command.Parameters.AddWithValue(name, value ?? DBNull.Value);
        command.ExecuteNonQuery();
    }
}
