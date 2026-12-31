using System.Collections.Immutable;

namespace Cactus.Core.Library;

/// <param name="Added">In milliseconds since 1970, as on Android.</param>
/// <param name="FolderId">Null outside every folder. Android has no folders.</param>
/// <param name="Position">The place on the bookmarks bar and in its menus, or null until the user moves something there.</param>
public sealed record Bookmark(string Url, string Title, long Added, long? FolderId = null, long? Position = null)
{
    public string Name => string.IsNullOrWhiteSpace(Title) ? AddressInput.ToDisplay(Url) : Title;
}

public sealed record BookmarkFolder(long Id, string Name, long? ParentId = null, long? Position = null);

/// <summary>Either a folder or a bookmark.</summary>
public readonly record struct BookmarkEntry(BookmarkFolder? Folder, Bookmark? Bookmark)
{
    public long? Position => Folder is null ? Bookmark?.Position : Folder.Position;

    /// <summary>The same folder or bookmark, even if its name or place changed.</summary>
    public bool IsSameAs(BookmarkEntry other) => Folder?.Id == other.Folder?.Id && Bookmark?.Url == other.Bookmark?.Url;
}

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

    /// <summary>
    /// The order of the bookmarks bar: first what the user put in place, and then folders by name and bookmarks with the
    /// oldest first, so nothing moves when a bookmark is added.
    /// </summary>
    public IEnumerable<BookmarkEntry> BarOrder(long? folder) =>
        FoldersIn(folder).Select(inside => new BookmarkEntry(inside, null))
            .Concat(BookmarksIn(folder).Reverse().Select(bookmark => new BookmarkEntry(null, bookmark)))
            .OrderBy(entry => entry.Position ?? long.MaxValue);

    /// <summary>Moves an entry in front of another one in the same folder, or to the end with null.</summary>
    public BookmarkState MoveBefore(BookmarkEntry moved, BookmarkEntry? next)
    {
        if (Current(moved) is not { } entry || (next is { } target && target.IsSameAs(moved))) return this;
        var order = BarOrder(entry.Folder is { } folder ? folder.ParentId : entry.Bookmark!.FolderId).Where(other => !other.IsSameAs(entry)).ToList();
        var place = next is { } before ? order.FindIndex(before.IsSameAs) : order.Count;
        if (place < 0) return this;
        order.Insert(place, entry);
        var (bookmarks, folders) = (Bookmarks.ToBuilder(), Folders.ToBuilder());
        for (var i = 0; i < order.Count; i++)
        {
            if (order[i].Folder is { } inside) folders[inside.Id] = inside with { Position = i };
            else bookmarks[order[i].Bookmark!.Url] = order[i].Bookmark! with { Position = i };
        }
        return new BookmarkState(bookmarks.ToImmutable(), folders.ToImmutable());
    }

    /// <summary>Moves an entry to the end of a folder. A folder can't go into itself.</summary>
    public BookmarkState MoveInto(BookmarkEntry moved, long folder)
    {
        if (Current(moved) is not { } entry || FindFolder(folder) is null) return this;
        if (entry.Bookmark is { } bookmark)
            return bookmark.FolderId == folder ? this : Put(bookmark with { FolderId = folder, Position = null });
        var inner = entry.Folder!;
        if (inner.ParentId == folder || inner.Id == folder || Tree(inner.Id).Any(inside => inside.Folder.Id == folder)) return this;
        return this with { Folders = Folders.SetItem(inner.Id, inner with { ParentId = folder, Position = null }) };
    }

    private BookmarkEntry? Current(BookmarkEntry entry) => entry.Folder is { } folder
        ? FindFolder(folder.Id) is { } known ? new BookmarkEntry(known, null) : null
        : Find(entry.Bookmark!.Url) is { } bookmark ? new BookmarkEntry(null, bookmark) : null;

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
