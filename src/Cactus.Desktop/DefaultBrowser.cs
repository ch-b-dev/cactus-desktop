using System.ComponentModel;
using System.Diagnostics;
using Microsoft.Win32;

namespace Cactus.Desktop;

/// <summary>Whether Windows opens links with Cactus. The installer registers it, and only the user can choose it.</summary>
public static class DefaultBrowser
{
    // The same names as in installer/cactus.iss
    private const string AppName = "Cactus Desktop";
    private const string LinkType = "CactusDesktop.Link";

    /// <summary>False for a copy that wasn't installed.</summary>
    public static bool CanBeChosen => Read(@"Software\RegisteredApplications", AppName) is not null;

    public static bool IsCactus =>
        Read(@"Software\Microsoft\Windows\Shell\Associations\UrlAssociations\https\UserChoice", "ProgId") == LinkType;

    /// <summary>Opens the page of the Windows settings where the user can choose.</summary>
    public static void OpenSettings()
    {
        try
        {
            using var process = Process.Start(
                new ProcessStartInfo("ms-settings:defaultapps?registeredAppUser=" + Uri.EscapeDataString(AppName)) { UseShellExecute = true });
        }
        catch (Win32Exception)
        {
            // Windows without its settings app has no such page
        }
    }

    private static string? Read(string path, string name)
    {
        using var key = Registry.CurrentUser.OpenSubKey(path);
        return key?.GetValue(name) as string;
    }
}
