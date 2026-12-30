namespace Cactus.Core;

/// <summary>The current settings, shared by all windows. Call <see cref="Update"/> on the interface thread.</summary>
public sealed class SettingsService(SettingsStore store, AppSettings initial)
{
    private Task saving = Task.CompletedTask;

    public AppSettings Current { get; private set; } = initial;

    public event EventHandler? Changed;

    /// <summary>The settings couldn't be written. They still count until the browser is closed.</summary>
    public event EventHandler? SaveFailed;

    public void Update(Func<AppSettings, AppSettings> change)
    {
        var updated = change(Current);
        if (updated == Current) return;
        Current = updated;
        Changed?.Invoke(this, EventArgs.Empty);
        saving = SaveAfterAsync(saving, updated);
    }

    /// <summary>Waits until everything is written, for example before the app ends.</summary>
    public Task FlushAsync() => saving;

    private async Task SaveAfterAsync(Task previous, AppSettings settings)
    {
        await previous.ConfigureAwait(false);
        try
        {
            await store.SaveAsync(settings).ConfigureAwait(false);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            SaveFailed?.Invoke(this, EventArgs.Empty);
        }
    }
}
