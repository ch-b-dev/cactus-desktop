using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using Cactus.Core.Library;

namespace Cactus.Desktop;

/// <summary>What the user can do with a downloaded file.</summary>
public static class FileActions
{
    /// <summary>Opens the file with its app. Programs are only shown, so nothing starts by accident.</summary>
    public static bool Open(Download download) =>
        download.IsProgram ? ShowInFolder(download) : Start(new ProcessStartInfo(download.Path) { UseShellExecute = true }, download);

    // A file name can't contain a quote on Windows
    public static void ShowInFolder(string path)
    {
        if (File.Exists(path)) Process.Start("explorer.exe", $"/select,\"{path}\"")?.Dispose();
    }

    public static bool ShowInFolder(Download download) =>
        Start(new ProcessStartInfo("explorer.exe", $"/select,\"{download.Path}\""), download);

    private static bool Start(ProcessStartInfo info, Download download)
    {
        if (download.State != DownloadState.Done || !File.Exists(download.Path)) return false;
        try
        {
            using var process = Process.Start(info);
            return true;
        }
        catch (Win32Exception)
        {
            // No app can open it, or the user said no to Windows
            return false;
        }
    }
}
