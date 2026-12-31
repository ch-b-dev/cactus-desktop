using Cactus.AdBlock;
using System.Reflection;
using System.Windows.Media;
using Cactus.Core;
using Cactus.Core.Updates;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Cactus.Desktop.ViewModels;

public sealed record ThemeOption(string Name, bool Dark);

public sealed record StartupOption(string Name, bool RestoreTabs);

public sealed record SleepOption(string Name, int Minutes);

/// <summary>A choice with a picture of itself.</summary>
public sealed record WallpaperOption(Wallpaper Wallpaper)
{
    public string Name => Wallpaper.Name;
}

public sealed record AccentOption(AccentColor Color)
{
    public string Name => Color.Name;
    public Brush Brush { get; } = ThemeManager.ToBrush(Rgb.Parse(Color.Hex));
}

public sealed partial class SettingsViewModel(SettingsService settings, AdBlocker blocker, SecurityViewModel security, UpdateService updates) : ObservableObject, IDisposable
{
    public BlockingViewModel Blocking { get; } = new(settings, blocker);
    public SecurityViewModel Security => security;
    public UpdatesViewModel Updates { get; } = new(settings, updates);

    public IReadOnlyList<ThemeOption> Themes { get; } = [new("Dark", true), new("Light", false)];
    public IReadOnlyList<StartupOption> StartupOptions { get; } = [new("Open the tabs from last time", true), new("Open the start page", false)];
    public IReadOnlyList<SleepOption> SleepOptions { get; } =
        [new("After 5 minutes", 5), new("After 15 minutes", 15), new("After 1 hour", 60), new("Never", 0)];
    public IReadOnlyList<AccentOption> Accents { get; } = [.. AccentColor.All.Select(color => new AccentOption(color))];
    public IReadOnlyList<WallpaperOption> Wallpapers { get; } = [.. Cactus.Core.Wallpaper.All.Select(wallpaper => new WallpaperOption(wallpaper))];
    public IReadOnlyList<SearchEngine> SearchEngines => SearchEngine.All;

    public string Version { get; } = Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "";

    // A list without a selection gives null, which must not change anything

    public ThemeOption? Theme
    {
        get => Themes.First(theme => theme.Dark == settings.Current.DarkTheme);
        set
        {
            if (value is not null) settings.Update(current => current with { DarkTheme = value.Dark });
        }
    }

    public bool IsDark => settings.Current.DarkTheme;

    public WallpaperOption? Wallpaper
    {
        get => Wallpapers.First(option => option.Wallpaper == settings.Current.GetWallpaper());
        set
        {
            if (value is not null) settings.Update(current => current with { WallpaperId = value.Wallpaper.Id });
        }
    }

    public bool ShowBookmarksBar
    {
        get => settings.Current.ShowBookmarksBar;
        set => settings.Update(current => current with { ShowBookmarksBar = value });
    }

    public bool VerticalTabs
    {
        get => settings.Current.VerticalTabs;
        set => settings.Update(current => current with { VerticalTabs = value });
    }

    public bool MouseGestures
    {
        get => settings.Current.MouseGestures;
        set => settings.Update(current => current with { MouseGestures = value });
    }

    public bool GlassBars
    {
        get => settings.Current.GlassBars;
        set => settings.Update(current => current with { GlassBars = value });
    }

    public AccentOption? Accent
    {
        get => Accents.First(accent => accent.Color == settings.Current.GetAccentColor());
        set
        {
            if (value is not null) settings.Update(current => current with { AccentColorId = value.Color.Id });
        }
    }

    public StartupOption? Startup
    {
        get => StartupOptions.First(option => option.RestoreTabs == settings.Current.RestoreTabs);
        set
        {
            if (value is not null) settings.Update(current => current with { RestoreTabs = value.RestoreTabs });
        }
    }

    /// <summary>Null if the file has another number. That one counts too.</summary>
    public SleepOption? Sleep
    {
        get => SleepOptions.FirstOrDefault(option => option.Minutes == settings.Current.SleepAfterMinutes);
        set
        {
            if (value is not null) settings.Update(current => current with { SleepAfterMinutes = value.Minutes });
        }
    }

    public bool CanBeDefault { get; } = DefaultBrowser.CanBeChosen;

    [RelayCommand]
    private static void ChooseDefault() => DefaultBrowser.OpenSettings();

    public SearchEngine? Engine
    {
        get => settings.Current.GetSearchEngine();
        set
        {
            if (value is not null) settings.Update(current => current with { SearchEngineId = value.Id });
        }
    }

    public bool SuggestSearches
    {
        get => settings.Current.SuggestSearches;
        set => settings.Update(current => current with { SuggestSearches = value });
    }

    public string SuggestionText => $"Cactus sends what you type to {settings.Current.GetSearchEngine().Name} while you type, but never from private windows. Suggestions from your bookmarks and history stay on this PC, also when this is off.";

    /// <summary>Another window can have changed the settings.</summary>
    public void Refresh()
    {
        OnPropertyChanged(nameof(Theme));
        OnPropertyChanged(nameof(IsDark));
        OnPropertyChanged(nameof(Wallpaper));
        OnPropertyChanged(nameof(Accent));
        OnPropertyChanged(nameof(ShowBookmarksBar));
        OnPropertyChanged(nameof(GlassBars));
        OnPropertyChanged(nameof(VerticalTabs));
        OnPropertyChanged(nameof(MouseGestures));
        OnPropertyChanged(nameof(Engine));
        OnPropertyChanged(nameof(Startup));
        OnPropertyChanged(nameof(Sleep));
        OnPropertyChanged(nameof(SuggestSearches));
        OnPropertyChanged(nameof(SuggestionText));
        Updates.Refresh();
        Blocking.Refresh();
        Security.Refresh();
    }

    public void Dispose()
    {
        Blocking.Dispose();
        Updates.Dispose();
    }
}
