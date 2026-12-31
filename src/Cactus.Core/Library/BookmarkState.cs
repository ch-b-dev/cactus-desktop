using System.Collections.Immutable;

namespace Cactus.Core.Library;

/// <param name="Added">In milliseconds since 1970, as on Android.</param>
/// <param name="FolderId">Null outside every folder. Android has no folders.</param>
public sealed record Bookmark(string Url, string Title, long Added, long? FolderId = null)
{
    public string Name => string.IsNullOrWhiteSpace(Title) ? AddressInput.ToDisplay(Url) : Title;
}

public sealed record BookmarkFolder(long Id, string Name, long? ParentId = null);

/// <summary>All bookmarks and folders. An address is only in one folder, because it is the key on Android too.</summary>
public sealed record BookmarkState(ImmutableDictionary<string, Bookmark> Bookmarks, ImmutableDictionary<long, BookmarkFolder> Folders)
{
    public static BookmarkState Empty { get; } =
        new(ImmutableDictionary<string, Bookmark>.Empty, ImmutableDictionary<long, BookmarkFolder>.Empty);

    /// <summary>Entries that point to a missing folder, or folders inside themselves, move to the top.</summary>
    public static BookmarkState Create(IEnumerable<Bookmark> bookmarks, IEnumerable<BookmarkFolder> folders)
    {
        var byId = folders.ToImmutableDictionary(folder => folder.Id);
        foreach (var folder in byId.Values)
        {
            var seen = new HashSet<long> { folder.Id };
            for (var parent = folder.ParentId; parent is { } id; parent = byId[id].ParentId)
            {
                if (seen.Add(id) && byId.ContainsKey(id)) continue;
                byId = byId.SetItem(folder.Id, byId[folder.Id] with { ParentId = null });
                break;
            }
        }
        return new BookmarkState(
            bookmarks.ToImmutableDictionary(
                bookmark => bookmark.Url,
                bookmark => bookmark.FolderId is { } id && !byId.ContainsKey(id) ? bookmark with { FolderId = null } : bookmark),
            byId);
    }

    public Bookmark? Find(string url) => Bookmarks.GetValueOrDefault(url);

    public BookmarkFolder? FindFolder(long? id) => id is { } known ? Folders.GetValueOrDefault(known) : null;

    public IEnumerable<BookmarkFolder> FoldersIn(long? parent) => Folders.Values
        .Where(folder => folder.ParentId == parent)
        .OrderBy(folder => folder.Name, StringComparer.CurrentCultureIgnoreCase).ThenBy(folder => folder.Id);

    /// <summary>Newest first, as on Android.</summary>
    public IEnumerable<Bookmark> BookmarksIn(long? folder) => NewestFirst(Bookmarks.Values.Where(bookmark => bookmark.FolderId == folder));

    /// <summary>Oldest first, so nothing moves when a bookmark is added.</summary>
    public IEnumerable<Bookmark> BookmarksInOldestFirst(long? folder) => BookmarksIn(folder).Reverse();

    public IEnumerable<Bookmark> Search(string text) => NewestFirst(Bookmarks.Values.Where(bookmark =>
        bookmark.Title.Contains(text, StringComparison.CurrentCultureIgnoreCase) ||
        bookmark.Url.Contains(text, StringComparison.OrdinalIgnoreCase)));

    /// <summary>Every folder with its depth, in the order of a tree.</summary>
    public IEnumerable<(BookmarkFolder Folder, int Depth)> Tree(long? parent = null, int depth = 0) =>
        FoldersIn(parent).SelectMany(folder => Tree(folder.Id, depth + 1).Prepend((folder, depth)));

    /// <summary>Adds the bookmark, or replaces the one with the same address.</summary>
    public BookmarkState Put(Bookmark bookmark) => this with
    {
        Bookmarks = Bookmarks.SetItem(bookmark.Url, FindFolder(bookmark.FolderId) is null ? bookmark with { FolderId = null } : bookmark)
    };

    public BookmarkState Remove(string url) => this with { Bookmarks = Bookmarks.Remove(url) };

    public BookmarkState AddFolder(string name, long? parent, out BookmarkFolder added)
    {
        added = new BookmarkFolder(Folders.Keys.DefaultIfEmpty().Max() + 1, name, FindFolder(parent)?.Id);
        return this with { Folders = Folders.Add(added.Id, added) };
    }

    public BookmarkState RenameFolder(long id, string name) =>
        FindFolder(id) is { } folder ? this with { Folders = Folders.SetItem(id, folder with { Name = name }) } : this;

    /// <summary>Removes the folder with everything in it.</summary>
    public BookmarkState RemoveFolder(long id)
    {
        if (FindFolder(id) is null) return this;
        var gone = Tree(id).Select(entry => entry.Folder.Id).Append(id).ToHashSet();
        return new BookmarkState(
            Bookmarks.RemoveRange(Bookmarks.Values.Where(bookmark => bookmark.FolderId is { } folder && gone.Contains(folder)).Select(bookmark => bookmark.Url)),
            Folders.RemoveRange(gone));
    }

    /// <summary>How many bookmarks are in the folder and in those inside it.</summary>
    public int CountIn(long id) => Bookmarks.Values.Count(bookmark => bookmark.FolderId == id) + FoldersIn(id).Sum(folder => CountIn(folder.Id));

    private static IEnumerable<Bookmark> NewestFirst(IEnumerable<Bookmark> bookmarks) =>
        bookmarks.OrderByDescending(bookmark => bookmark.Added).ThenBy(bookmark => bookmark.Url, StringComparer.Ordinal);
}
