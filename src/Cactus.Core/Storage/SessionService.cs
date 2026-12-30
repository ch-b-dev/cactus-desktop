using System.Collections.Immutable;
using Cactus.Core.Tabs;
using Microsoft.Data.Sqlite;

namespace Cactus.Core.Storage;

/// <summary>Saves the open tabs in the background, a moment after they change.</summary>
public sealed class SessionService(string path, TimeSpan delay)
{
    private readonly Lock gate = new();
    private readonly Dictionary<long, TabState?> waiting = [];
    private BrowserDatabase? database;
    private Task writing = Task.CompletedTask;
    private CancellationTokenSource? pause;

    /// <summary>The tabs can't be saved or read. It can come from any thread.</summary>
    public event EventHandler? Failed;

    /// <summary>The windows from last time. It is empty when they can't be read, so the browser always starts.</summary>
    public Task<ImmutableArray<SavedWindow>> LoadAsync() => Task.Run(() =>
    {
        try
        {
            database = BrowserDatabase.Open(path);
            return database.LoadWindows();
        }
        catch (Exception e) when (BrowserDatabase.IsStorageProblem(e))
        {
            // Without a database nothing is written, so a file from a newer version stays as it is
            database = null;
            return [];
        }
    });

    public bool IsAvailable => Database is not null;

    /// <summary>The file with the tabs, for the other things that are kept there. Null when it can't be used.</summary>
    public BrowserDatabase? Database => database;

    /// <summary>Null forgets the window.</summary>
    public void Save(long windowId, TabState? tabs)
    {
        if (database is null) return;
        lock (gate)
        {
            waiting[windowId] = tabs;
            if (pause is not null) return;
            pause = new CancellationTokenSource();
            writing = WriteAfterAsync(writing, pause.Token);
        }
    }

    /// <summary>Writes what is waiting now, for example before the app ends.</summary>
    public Task FlushAsync()
    {
        lock (gate)
        {
            pause?.Cancel();
            return writing;
        }
    }

    private async Task WriteAfterAsync(Task previous, CancellationToken hurry)
    {
        await Task.Delay(delay, hurry).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing | ConfigureAwaitOptions.ForceYielding);
        await previous.ConfigureAwait(false);
        Dictionary<long, TabState?> batch;
        lock (gate)
        {
            batch = new Dictionary<long, TabState?>(waiting);
            waiting.Clear();
            pause?.Dispose();
            pause = null;
        }
        try
        {
            database!.SaveWindows(batch);
        }
        catch (Exception e) when (BrowserDatabase.IsStorageProblem(e))
        {
            Failed?.Invoke(this, EventArgs.Empty);
        }
    }
}
