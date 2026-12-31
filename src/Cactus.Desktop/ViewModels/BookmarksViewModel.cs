using System.Windows.Media;
using Cactus.Core;
using Cactus.Core.Library;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Cactus.Desktop.ViewModels;

/// <summary>A line in the list: either a folder or a bookmark.</summary>
/// <param name="Icon">The logo of the site, if it is known.</param>
public sealed record BookmarkRow(BookmarkFolder? Folder, Bookmark? Bookmark, int Count, ImageSource? Icon = null)
{
    public bool IsFolder => Folder is not null;
    public BookmarkEntry Entry => new(Folder, Bookmark);
    public string Name => Folder?.Name ?? Bookmark!.Name;
    public string Details => Folder is null ? AddressInput.ToDisplay(Bookmark!.Url) : Count == 1 ? "1 bookmark" : $"{Count} bookmarks";

    /// <summary>A bookmark without a name is only its logo on the bookmarks bar.</summary>
    public bool HasBarName => Folder is not null || !string.IsNullOrWhiteSpace(Bookmark!.Title);

    /// <summary>The whole name, and where a bookmark leads.</summary>
    public string Tip => Folder is null && Details != Name ? $"{Name}\n{Details}" : Name;

    /// <summary>What screen readers say.</summary>
    public override string ToString() => Name;
}

public sealed partial class BookmarksViewModel : ObservableObject, IDisposable
{
    // More never fit on a screen
    private const int MaxInBar = 100;

    private readonly LibraryService library;
    private readonly Action<string, bool> open;
    private readonly Action<Notice> notify;
    private readonly SiteIcons icons;
    private long? folder;

    /// <param name="open">Opens an address, in a new tab if the second value is true.</param>
    public BookmarksViewModel(LibraryService library, Action<string, bool> open, Action<Notice> notify, SiteIcons icons)
    {
        this.library = library;
        this.open = open;
        this.notify = notify;
        this.icons = icons;
        icons.Changed += OnChanged;
        library.BookmarksChanged += OnChanged;
        Refresh();
        RefreshBar();
    }

    [ObservableProperty]
    public partial IReadOnlyList<BookmarkRow> Rows { get; private set; } = [];

    [ObservableProperty]
    public partial string SearchText { get; set; } = "";

    /// <summary>The path of the open folder, or null at the top.</summary>
    [ObservableProperty]
    public partial string? FolderPath { get; private set; }

    /// <summary>Why the list is empty, or null when it isn't.</summary>
    [ObservableProperty]
    public partial string? EmptyText { get; private set; }

    /// <summary>The first folders and bookmarks for the bookmarks bar.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsBarEmpty))]
    public partial IReadOnlyList<BookmarkRow> BarRows { get; private set; } = [];

    public bool IsBarEmpty => BarRows.Count == 0;

    /// <summary>What the bookmarks bar shows for a folder, or for the top.</summary>
    public IReadOnlyList<BookmarkRow> RowsIn(long? parent)
    {
        var state = library.Bookmarks;
        return
        [
            .. state.BarOrder(parent).Select(entry => new BookmarkRow(entry.Folder, entry.Bookmark, 0, entry.Bookmark is { } bookmark ? icons.Get(bookmark.Url) : null))
        ];
    }

    /// <summary>Moves something on the bar in front of another thing, or to the end with null.</summary>
    public void MoveBefore(BookmarkRow moved, BookmarkRow? next) => library.SetBookmarks(library.Bookmarks.MoveBefore(moved.Entry, next?.Entry));

    public void MoveInto(BookmarkRow moved, BookmarkRow folder) => library.SetBookmarks(library.Bookmarks.MoveInto(moved.Entry, folder.Folder!.Id));

    public void Dispose()
    {
        library.BookmarksChanged -= OnChanged;
        icons.Changed -= OnChanged;
    }

    public void Open(BookmarkRow row, bool inNewTab)
    {
        if (row.Bookmark is { } bookmark)
        {
            open(bookmark.Url, inNewTab);
            return;
        }
        folder = row.Folder!.Id;
        // Also shows the folder
        if (SearchText.Length > 0) SearchText = "";
        else Refresh();
    }

    [RelayCommand]
    private void Up()
    {
        folder = library.Bookmarks.FindFolder(folder)?.ParentId;
        Refresh();
    }

    /// <summary>Adds a folder to the open one.</summary>
    public BookmarkEditorViewModel AddFolder() => AddFolder(folder);

    public BookmarkEditorViewModel AddFolder(long? parent)
    {
        library.SetBookmarks(library.Bookmarks.AddFolder("New folder", parent, out var added));
        return new BookmarkEditorViewModel(library, added, Remove, notify);
    }

    public BookmarkEditorViewModel Edit(BookmarkRow row) => row.Folder is { } edited
        ? new BookmarkEditorViewModel(library, edited, Remove, notify)
        : new BookmarkEditorViewModel(library, row.Bookmark!, isNew: false, Remove, notify);

    /// <summary>Bookmarks the page if it isn't yet, and lets the user change the bookmark.</summary>
    public BookmarkEditorViewModel EditPage(string url, string title)
    {
        var known = library.Bookmarks.Find(url);
        // Only the user decides that a bookmark has no name
        var bookmark = known ?? new Bookmark(url, string.IsNullOrWhiteSpace(title) ? AddressInput.ToDisplay(url) : title, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        if (known is null) library.SetBookmarks(library.Bookmarks.Put(bookmark));
        return new BookmarkEditorViewModel(library, bookmark, isNew: known is null, Remove, notify);
    }

    public void Remove(BookmarkRow row)
    {
        var before = library.Bookmarks;
        var after = row.Folder is { } gone ? before.RemoveFolder(gone.Id) : before.Remove(row.Bookmark!.Url);
        library.SetBookmarks(after);
        notify(new Notice(row.IsFolder ? $"Folder \"{row.Name}\" removed." : "Bookmark removed.", "Undo", () =>
        {
            // Only what was removed comes back, so other changes in the meantime stay
            var now = library.Bookmarks;
            library.SetBookmarks(BookmarkState.Create(
                before.Bookmarks.Values.Where(old => after.Find(old.Url) is null && now.Find(old.Url) is null).Concat(now.Bookmarks.Values),
                before.Folders.Values.Where(old => after.FindFolder(old.Id) is null && now.FindFolder(old.Id) is null).Concat(now.Folders.Values)));
        }));
    }

    public void Import(string html)
    {
        if (BookmarkFile.Import(library.Bookmarks, html, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()) is not { } result)
        {
            notify(new Notice("This file has no bookmarks in the format that browsers use."));
            return;
        }
        library.SetBookmarks(result.State);
        notify(new Notice(result.Added == 1 ? "1 bookmark added." : $"{result.Added} bookmarks added."));
    }

    public string Export() => BookmarkFile.Export(library.Bookmarks);

    public void Notify(string text) => notify(new Notice(text));

    partial void OnSearchTextChanged(string value) => Refresh();

    private void OnChanged(object? sender, EventArgs e)
    {
        Refresh();
        RefreshBar();
    }

    private void RefreshBar()
    {
        IReadOnlyList<BookmarkRow> rows = [.. RowsIn(null).Take(MaxInBar)];
        // Logos of other sites come all the time, and must not disturb a button under the mouse
        if (!rows.SequenceEqual(BarRows)) BarRows = rows;
    }

    private void Refresh()
    {
        var state = library.Bookmarks;
        if (state.FindFolder(folder) is null) folder = null;
        var text = SearchText.Trim();
        Rows = text.Length > 0
            ? [.. state.Search(text).Select(bookmark => new BookmarkRow(null, bookmark, 0, icons.Get(bookmark.Url)))]
            :
            [
                .. state.FoldersIn(folder).Select(inside => new BookmarkRow(inside, null, state.CountIn(inside.Id))),
                .. state.BookmarksIn(folder).Select(bookmark => new BookmarkRow(null, bookmark, 0, icons.Get(bookmark.Url)))
            ];
        var path = new List<string>();
        for (var step = state.FindFolder(folder); step is not null; step = state.FindFolder(step.ParentId)) path.Insert(0, step.Name);
        FolderPath = path.Count == 0 || text.Length > 0 ? null : string.Join(" / ", path);
        EmptyText = Rows.Count > 0 ? null
            : text.Length > 0 ? "Nothing found"
            : folder is not null ? "This folder is empty"
            : "No bookmarks yet. Press Ctrl+D on a page to add it.";
    }
}

/// <param name="Depth">How far the name is moved to the right in a list.</param>
public sealed record FolderChoice(long? Id, string Name, int Depth);

/// <summary>Changes the name, address and place of a bookmark, or the name of a folder.</summary>
public sealed partial class BookmarkEditorViewModel : ObservableObject
{
    private readonly LibraryService library;
    private readonly Action<BookmarkRow> remove;
    private readonly Action<Notice> notify;
    private readonly BookmarkRow edited;

    public BookmarkEditorViewModel(LibraryService library, Bookmark bookmark, bool isNew, Action<BookmarkRow> remove, Action<Notice> notify)
        : this(library, new BookmarkRow(null, bookmark, 0), isNew ? "Bookmark added" : "Edit bookmark", remove, notify)
    {
        Folders = [new FolderChoice(null, "Bookmarks", 0), .. library.Bookmarks.Tree().Select(entry => new FolderChoice(entry.Folder.Id, entry.Folder.Name, entry.Depth + 1))];
        Folder = Folders.FirstOrDefault(choice => choice.Id == bookmark.FolderId) ?? Folders[0];
    }

    public BookmarkEditorViewModel(LibraryService library, BookmarkFolder folder, Action<BookmarkRow> remove, Action<Notice> notify)
        : this(library, new BookmarkRow(folder, null, 0), "Edit folder", remove, notify)
    {
    }

    private BookmarkEditorViewModel(LibraryService library, BookmarkRow edited, string heading, Action<BookmarkRow> remove, Action<Notice> notify)
    {
        this.library = library;
        this.edited = edited;
        this.remove = remove;
        this.notify = notify;
        Heading = heading;
        Name = edited.Bookmark?.Title ?? edited.Name;
        Address = edited.Bookmark?.Url ?? "";
    }

    public string Heading { get; }

    [ObservableProperty]
    public partial string Name { get; set; }

    /// <summary>Where the bookmark leads. Empty for a folder.</summary>
    [ObservableProperty]
    public partial string Address { get; set; }

    /// <summary>The places for a bookmark. Empty for a folder, which stays where it is.</summary>
    public IReadOnlyList<FolderChoice> Folders { get; } = [];

    [ObservableProperty]
    public partial FolderChoice? Folder { get; set; }

    public bool HasPlace => !edited.IsFolder;

    public string NameHint => edited.IsFolder ? "Name" : "No name: only the icon on the bar";

    /// <summary>Does nothing if the bookmark or folder is gone in the meantime.</summary>
    public void Apply()
    {
        var name = Name.Trim();
        var state = library.Bookmarks;
        if (edited.Folder is { } folder)
        {
            if (name.Length > 0 && name != state.FindFolder(folder.Id)?.Name) library.SetBookmarks(state.RenameFolder(folder.Id, name));
        }
        else if (state.Find(edited.Bookmark!.Url) is { } bookmark)
        {
            var after = bookmark with { Title = name, FolderId = Folder?.Id, Url = NewUrl(state, bookmark.Url) };
            // Its place in the old folder means nothing in the new one
            if (after.FolderId != bookmark.FolderId) after = after with { Position = null };
            if (after != bookmark) library.SetBookmarks((after.Url == bookmark.Url ? state : state.Remove(bookmark.Url)).Put(after));
        }
    }

    public void Remove() => remove(edited);

    /// <summary>The typed address, or the old one if the new one can't be used.</summary>
    private string NewUrl(BookmarkState state, string old)
    {
        if (Address.Trim() == old) return old;
        if (AddressInput.ToAddress(Address) is not { } url || !Uri.TryCreate(url, UriKind.Absolute, out _))
        {
            notify(new Notice("The bookmark keeps its old address, because the new one isn't a web address."));
            return old;
        }
        // An address has only one bookmark, and the other one must not get lost
        if (url == old || state.Find(url) is null) return url;
        notify(new Notice("The bookmark keeps its old address, because the new one has a bookmark already."));
        return old;
    }
}
