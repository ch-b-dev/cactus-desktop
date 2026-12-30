using Cactus.Core;
using Cactus.Core.Library;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Cactus.Desktop.ViewModels;

public sealed record HistoryDay(string Name)
{
    /// <summary>What screen readers say.</summary>
    public override string ToString() => Name;
}

public sealed record HistoryRow(HistoryEntry Entry, string Time)
{
    public string Name => Entry.Name;
    public string Address => AddressInput.ToDisplay(Entry.Url);

    /// <summary>What screen readers say.</summary>
    public override string ToString() => Name;
}

public enum HistoryRange
{
    LastHour,
    Today,
    Everything
}

public sealed partial class HistoryViewModel : ObservableObject, IDisposable
{
    private const int Limit = 1000;
    private readonly LibraryService library;
    private readonly Action<string, bool> open;
    private readonly Func<DateTime, Task> clearEngine;
    private readonly TimeProvider clock;
    private int searches;

    /// <param name="open">Opens an address, in a new tab if the second value is true.</param>
    /// <param name="clearEngine">Clears what the engine remembers about visited pages since that time.</param>
    public HistoryViewModel(LibraryService library, Action<string, bool> open, Func<DateTime, Task> clearEngine, TimeProvider? clock = null)
    {
        this.library = library;
        this.open = open;
        this.clearEngine = clearEngine;
        this.clock = clock ?? TimeProvider.System;
        library.HistoryChanged += OnChanged;
    }

    /// <summary><see cref="HistoryDay"/> and the <see cref="HistoryRow"/> items below it.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<object> Rows { get; private set; } = [];

    [ObservableProperty]
    public partial string SearchText { get; set; } = "";

    [ObservableProperty]
    public partial string? EmptyText { get; private set; }

    /// <summary>The list is only loaded while somebody can see it.</summary>
    [ObservableProperty]
    public partial bool IsShown { get; set; }

    public void Dispose() => library.HistoryChanged -= OnChanged;

    public void Open(HistoryRow row, bool inNewTab) => open(row.Entry.Url, inNewTab);

    public void Delete(HistoryRow row) => library.DeleteVisit(row.Entry.Url);

    public async Task ClearAsync(HistoryRange range)
    {
        var now = clock.GetLocalNow();
        var since = range switch
        {
            HistoryRange.LastHour => now.AddHours(-1),
            HistoryRange.Today => StartOfDay(now),
            _ => DateTimeOffset.UnixEpoch
        };
        library.ClearHistory(since.ToUnixTimeMilliseconds());
        await clearEngine(since.LocalDateTime);
    }

    /// <summary>Loads the list again. If another search started in the meantime, this one is dropped.</summary>
    public async Task RefreshAsync()
    {
        if (!IsShown) return;
        var search = ++searches;
        var text = SearchText.Trim();
        var found = await library.SearchHistoryAsync(text, Limit);
        if (search != searches) return;
        var rows = new List<object>();
        var today = clock.GetLocalNow().Date;
        DateTime? day = null;
        foreach (var entry in found)
        {
            var time = TimeZoneInfo.ConvertTime(DateTimeOffset.FromUnixTimeMilliseconds(entry.LastVisited), clock.LocalTimeZone).DateTime;
            if (time.Date != day)
            {
                day = time.Date;
                rows.Add(new HistoryDay(day == today ? "Today" : day == today.AddDays(-1) ? "Yesterday" : time.ToString("D")));
            }
            rows.Add(new HistoryRow(entry, time.ToString("t")));
        }
        Rows = rows;
        EmptyText = rows.Count > 0 ? null : text.Length > 0 ? "Nothing found" : "Pages you open will show up here.";
    }

    partial void OnSearchTextChanged(string value) => _ = RefreshAsync();

    partial void OnIsShownChanged(bool value) => _ = RefreshAsync();

    private void OnChanged(object? sender, EventArgs e) => _ = RefreshAsync();

    private DateTimeOffset StartOfDay(DateTimeOffset time)
    {
        var midnight = DateTime.SpecifyKind(time.Date, DateTimeKind.Unspecified);
        return new DateTimeOffset(midnight, clock.LocalTimeZone.GetUtcOffset(midnight));
    }
}
