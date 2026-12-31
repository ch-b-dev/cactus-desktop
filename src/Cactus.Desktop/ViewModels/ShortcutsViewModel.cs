using System.Collections.ObjectModel;
using System.Windows.Media;
using Cactus.Core;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Cactus.Desktop.ViewModels;

/// <summary>A round button on the start page. Without a logo it shows the first letter on a color.</summary>
public sealed record ShortcutRow(Shortcut Shortcut, ImageSource? Icon)
{
    // White letters are easy to read on all of these
    private static readonly SolidColorBrush[] Colors =
        [.. new[] { "1F7A4D", "2563A8", "8A3FA0", "B0413E", "8A5A00", "0F766E", "5B4BC4", "A8326E" }.Select(color => ThemeManager.ToBrush(Rgb.Parse(color)))];

    public string Name => Shortcut.Name;
    public string Address => AddressInput.ToDisplay(Shortcut.Url);
    public string Letter => System.Globalization.StringInfo.GetNextTextElement(Name).ToUpperInvariant();
    public Brush Color => Colors[(SiteName.KeyOf(Shortcut.Url) ?? "").Sum(letter => letter) % Colors.Length];

    /// <summary>What screen readers say.</summary>
    public override string ToString() => Name;
}

/// <summary>The place at the end, which adds a shortcut.</summary>
public sealed record AddShortcutRow
{
    public override string ToString() => "Add shortcut";
}

/// <summary>The sites on the start page.</summary>
public sealed class ShortcutsViewModel : IDisposable
{
    private static readonly AddShortcutRow AddRow = new();
    private readonly SettingsService settings;
    private readonly SiteIcons icons;
    private readonly Action<string, bool> open;
    private readonly Action<Notice> notify;

    /// <param name="open">Opens an address, in a new tab if the second value is true.</param>
    public ShortcutsViewModel(SettingsService settings, SiteIcons icons, Action<string, bool> open, Action<Notice> notify)
    {
        this.settings = settings;
        this.icons = icons;
        this.open = open;
        this.notify = notify;
        settings.Changed += OnChanged;
        icons.Changed += OnChanged;
        Refresh();
    }

    /// <summary>The <see cref="ShortcutRow"/> items, and an <see cref="AddShortcutRow"/> at the end.</summary>
    public ObservableCollection<object> Rows { get; } = [];

    public void Dispose()
    {
        settings.Changed -= OnChanged;
        icons.Changed -= OnChanged;
    }

    public void Open(ShortcutRow row, bool inNewTab) => open(row.Shortcut.Url, inNewTab);

    public ShortcutEditorViewModel Add() => new(null, Put, Remove);

    public ShortcutEditorViewModel Edit(ShortcutRow row) => new(row.Shortcut, Put, Remove);

    /// <summary>Puts a page on the start page.</summary>
    public void AddPage(string url, string title)
    {
        if (settings.Current.Shortcuts.Any(shortcut => shortcut.Url == url))
        {
            notify(new Notice("This page is on the start page already."));
            return;
        }
        var name = title.Trim();
        Put(null, new Shortcut(name.Length > Shortcut.MaxTitle ? name[..Shortcut.MaxTitle].TrimEnd() : name, url));
        notify(new Notice("Added to the start page."));
    }

    public void Move(ShortcutRow row, int by) =>
        settings.Update(current => current with { Shortcuts = Shortcut.Move(current.Shortcuts, row.Shortcut, by) });

    public void Remove(Shortcut shortcut)
    {
        var place = settings.Current.Shortcuts.ToList().IndexOf(shortcut);
        if (place < 0) return;
        settings.Update(current => current with { Shortcuts = [.. current.Shortcuts.Where(other => other != shortcut)] });
        notify(new Notice("Shortcut removed.", "Undo", () => settings.Update(current =>
        {
            if (current.Shortcuts.Any(other => other.Url == shortcut.Url)) return current;
            var all = current.Shortcuts.ToList();
            all.Insert(Math.Min(place, all.Count), shortcut);
            return current with { Shortcuts = all };
        })));
    }

    private void Put(Shortcut? old, Shortcut changed) =>
        settings.Update(current => current with { Shortcuts = Shortcut.Put(current.Shortcuts, old, changed) });

    private void OnChanged(object? sender, EventArgs e) => Refresh();

    /// <summary>Only touches what changed, so the other buttons keep the focus and their menus.</summary>
    private void Refresh()
    {
        List<object> rows = [.. settings.Current.Shortcuts.Select(shortcut => new ShortcutRow(shortcut, icons.Get(shortcut.Url))), AddRow];
        while (Rows.Count > rows.Count) Rows.RemoveAt(Rows.Count - 1);
        for (var i = 0; i < rows.Count; i++)
        {
            if (i == Rows.Count) Rows.Add(rows[i]);
            else if (!Rows[i].Equals(rows[i])) Rows[i] = rows[i];
        }
    }
}

/// <summary>Adds or changes a shortcut. Nothing is saved before <see cref="Save"/>.</summary>
public sealed partial class ShortcutEditorViewModel(Shortcut? old, Action<Shortcut?, Shortcut> put, Action<Shortcut> remove) : ObservableObject
{
    public string Heading => old is null ? "Add shortcut" : "Edit shortcut";
    public bool IsKnown => old is not null;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanSave))]
    public partial string Address { get; set; } = old?.Url ?? "";

    [ObservableProperty]
    public partial string Name { get; set; } = old?.Title ?? "";

    public bool CanSave => Url is not null;

    private string? Url => AddressInput.ToAddress(Address) is { } url && Uri.TryCreate(url, UriKind.Absolute, out _) ? url : null;

    /// <summary>False if the address isn't one.</summary>
    public bool Save()
    {
        if (Url is not { } url) return false;
        put(old, new Shortcut(Name.Trim(), url));
        return true;
    }

    public void Remove()
    {
        if (old is not null) remove(old);
    }
}
