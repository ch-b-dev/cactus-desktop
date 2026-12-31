using System.Windows;
using System.Windows.Media;
using Cactus.Core;

namespace Cactus.Desktop;

/// <summary>Puts the colors of the chosen theme into the app, where every window picks them up at once.</summary>
public static class ThemeManager
{
    public static void Apply(ResourceDictionary resources, AppSettings settings)
    {
        var theme = settings.DarkTheme ? "Dark" : "Light";
        // The first dictionary in App.xaml is always the theme
        resources.MergedDictionaries[0] = new ResourceDictionary
        {
            Source = new Uri($"/Cactus;component/Themes/{theme}.xaml", UriKind.Relative)
        };
        var palette = Palette.Create(settings.GetAccentColor(), settings.DarkTheme);
        resources["Accent"] = ToBrush(palette.Accent);
        resources["OnAccent"] = ToBrush(palette.OnAccent);
        resources["AccentContainer"] = ToBrush(palette.Container);
        resources["OnAccentContainer"] = ToBrush(palette.OnContainer);
    }

    /// <summary>Private windows are violet, as private tabs are on Android, to tell them apart.</summary>
    public static void ApplyPrivate(ResourceDictionary resources, bool dark)
    {
        var palette = Palette.Create(AccentColor.FromId("VIOLET"), dark);
        resources["Accent"] = ToBrush(palette.Accent);
        resources["OnAccent"] = ToBrush(palette.OnAccent);
        resources["AccentContainer"] = ToBrush(palette.Container);
        resources["OnAccentContainer"] = ToBrush(palette.OnContainer);
        resources["Background"] = ToBrush(Rgb.Parse(dark ? "211733" : "F3ECFD"));
        resources["Card"] = ToBrush(Rgb.Parse(dark ? "2A1D41" : "ECE2FC"));
        resources["Field"] = ToBrush(Rgb.Parse(dark ? "33234F" : "E3D5FA"));
        resources["Menu"] = resources["Field"];
        resources["SelectedTab"] = ToBrush(Rgb.Parse(dark ? "46326B" : "D3BFF5"));
        resources["Outline"] = resources["SelectedTab"];
        resources["QuietText"] = ToBrush(Rgb.Parse(dark ? "BDB2CC" : "554A66"));
    }

    public static SolidColorBrush ToBrush(Rgb color)
    {
        var brush = new SolidColorBrush(Color.FromRgb(color.R, color.G, color.B));
        brush.Freeze();
        return brush;
    }
}
