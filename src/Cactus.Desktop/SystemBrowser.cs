using System.ComponentModel;
using System.Diagnostics;
using Cactus.Core;

namespace Cactus.Desktop;

public static class SystemBrowser
{
    /// <summary>Only web addresses are passed on, because Windows would start a program for anything else.</summary>
    public static bool Open(string url)
    {
        if (!AddressInput.IsWebUrl(url)) return false;
        try
        {
            // If Cactus is the main browser, the link would only come back
            using var process = Process.Start(new ProcessStartInfo(DefaultBrowser.IsCactus ? "microsoft-edge:" + url : url) { UseShellExecute = true });
            return true;
        }
        catch (Win32Exception)
        {
            return false;
        }
    }
}
