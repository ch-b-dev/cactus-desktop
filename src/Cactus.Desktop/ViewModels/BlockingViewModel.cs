using Cactus.AdBlock;
using Cactus.Core;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Cactus.Desktop.ViewModels;

public sealed record BlockingOption(string Name, bool IsOn);

/// <summary>The part of the settings about ads and trackers.</summary>
public sealed partial class BlockingViewModel : ObservableObject, IDisposable
{
    private readonly SettingsService settings;
    private readonly AdBlocker blocker;

    public BlockingViewModel(SettingsService settings, AdBlocker blocker)
    {
        this.settings = settings;
        this.blocker = blocker;
        OwnRules = settings.Current.OwnRules;
        blocker.RulesChanged += OnRulesChanged;
    }

    public IReadOnlyList<BlockingOption> Options { get; } = [new("On", true), new("Off", false)];

    public BlockingOption? Option
    {
        get => Options.First(option => option.IsOn == settings.Current.BlockAds);
        set
        {
            if (value is not null) settings.Update(current => current with { BlockAds = value.IsOn });
        }
    }

    public bool IsOn => settings.Current.BlockAds;

    public string ListText => blocker.ListDate is { } date && blocker.RuleCount > 0
        ? $"{blocker.RuleCount:N0} rules. EasyList and EasyPrivacy are from {date.LocalDateTime:d}. Cactus updates them weekly."
        : "Loading the block lists…";

    public IReadOnlyList<string> CustomLists => settings.Current.CustomLists;
    public IReadOnlyList<string> AllowedSites => settings.Current.AllowedSites;
    public bool HasAllowedSites => AllowedSites.Count > 0;

    /// <summary>What happened to the last command about lists.</summary>
    [ObservableProperty]
    public partial string Status { get; private set; } = "";

    [ObservableProperty]
    public partial string RulesStatus { get; private set; } = "";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(AddListCommand))]
    public partial string NewList { get; set; } = "";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveOwnRulesCommand))]
    public partial string OwnRules { get; set; }

    public void Dispose() => blocker.RulesChanged -= OnRulesChanged;

    /// <summary>Another window can have changed the settings.</summary>
    public void Refresh()
    {
        OnPropertyChanged(nameof(Option));
        OnPropertyChanged(nameof(IsOn));
        OnPropertyChanged(nameof(ListText));
        OnPropertyChanged(nameof(CustomLists));
        OnPropertyChanged(nameof(AllowedSites));
        OnPropertyChanged(nameof(HasAllowedSites));
        SaveOwnRulesCommand.NotifyCanExecuteChanged();
    }

    partial void OnOwnRulesChanged(string value) => RulesStatus = "";

    [RelayCommand]
    private async Task UpdateListsAsync()
    {
        Status = "Updating…";
        var failed = await blocker.UpdateAsync();
        Status = failed.Count == 0
            ? "Block lists updated"
            : $"Couldn't update {string.Join(", ", failed.Select(NameOf))}. The old lists stay in use.";
    }

    [RelayCommand(CanExecute = nameof(CanAddList))]
    private async Task AddListAsync()
    {
        var address = NewList.Trim();
        if (CustomLists.Contains(address))
        {
            Status = "This list is already in use.";
            return;
        }
        Status = "Loading the list…";
        if (!await blocker.AddListAsync(address))
        {
            Status = "There is no block list at this address. It must start with https://.";
            return;
        }
        // Not twice, because another window can have added it in the meantime
        settings.Update(current => current with { CustomLists = [.. current.CustomLists.Where(list => list != address), address] });
        NewList = "";
        Status = $"Added {NameOf(address)}";
    }

    [RelayCommand]
    private void RemoveList(string address)
    {
        settings.Update(current => current with { CustomLists = [.. current.CustomLists.Where(list => list != address)] });
        blocker.RemoveList(address);
        Status = $"Removed {NameOf(address)}";
    }

    [RelayCommand]
    private void BlockAgain(string site) =>
        settings.Update(current => current with { AllowedSites = [.. current.AllowedSites.Where(allowed => allowed != site)] });

    [RelayCommand(CanExecute = nameof(CanSaveOwnRules))]
    private void SaveOwnRules()
    {
        settings.Update(current => current with { OwnRules = OwnRules });
        RulesStatus = "Your rules are saved. They count for pages that load from now on.";
    }

    private bool CanAddList() => !string.IsNullOrWhiteSpace(NewList);

    private bool CanSaveOwnRules() => OwnRules != settings.Current.OwnRules;

    // WPF brings changes of single properties to the interface thread by itself
    private void OnRulesChanged(object? sender, EventArgs e) => OnPropertyChanged(nameof(ListText));

    private static string NameOf(string address) => Uri.TryCreate(address, UriKind.Absolute, out var uri) ? uri.Segments[^1] : address;
}
