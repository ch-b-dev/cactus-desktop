using Cactus.Core;
using Cactus.Core.Updates;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Cactus.Desktop.ViewModels;

/// <summary>The updates in the settings.</summary>
public sealed partial class UpdatesViewModel : ObservableObject, IDisposable
{
    private readonly SettingsService settings;
    private readonly UpdateService updates;

    public UpdatesViewModel(SettingsService settings, UpdateService updates)
    {
        this.settings = settings;
        this.updates = updates;
        updates.Changed += OnChanged;
    }

    public bool IsSupported => updates.IsSupported;

    public IReadOnlyList<SwitchOption> Options { get; } = [new("Check every day", true), new("Only when I ask", false)];

    public SwitchOption? Option
    {
        get => Options.First(option => option.IsOn == settings.Current.CheckForUpdates);
        set
        {
            if (value is not null) settings.Update(current => current with { CheckForUpdates = value.IsOn });
        }
    }

    private bool CanInstall => updates.State.Status is UpdateStatus.Available or UpdateStatus.InstallFailed;

    public string ButtonText => CanInstall ? "Update Cactus" : "Check for updates";

    public string Text => TextOf(updates.State) ?? "Cactus gets new versions from GitHub and only installs them when you say so.";

    /// <summary>Null when there is nothing to say.</summary>
    public static string? TextOf(UpdateState state) => state.Status switch
    {
        UpdateStatus.Checking => "Looking for a new version…",
        UpdateStatus.UpToDate => "You have the newest version.",
        UpdateStatus.Available => $"Cactus {state.Release!.Version} is available. Updating closes Cactus for a moment, and your tabs come back.",
        UpdateStatus.Downloading => $"Downloading Cactus {state.Release!.Version}: {state.Percent}%",
        UpdateStatus.CheckFailed => "Cactus couldn't look for a new version. Check your connection and try again.",
        UpdateStatus.InstallFailed => $"Cactus couldn't download version {state.Release!.Version}, or the file wasn't genuine. Nothing was changed.",
        _ => null
    };

    public void Refresh() => OnPropertyChanged(nameof(Option));

    public void Dispose() => updates.Changed -= OnChanged;

    [RelayCommand(CanExecute = nameof(CanRun))]
    private Task RunAsync() => CanInstall ? updates.InstallAsync() : updates.CheckAsync();

    private bool CanRun() => updates.State.Status is not (UpdateStatus.Checking or UpdateStatus.Downloading);

    private void OnChanged(object? sender, EventArgs e)
    {
        OnPropertyChanged(nameof(Text));
        OnPropertyChanged(nameof(ButtonText));
        RunCommand.NotifyCanExecuteChanged();
    }
}
