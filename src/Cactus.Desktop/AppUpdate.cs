using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Reflection;
using Cactus.Core;
using Cactus.Core.Updates;

namespace Cactus.Desktop;

/// <summary>Where new versions of Cactus come from, and how their installer runs.</summary>
public static class AppUpdate
{
    private const string Feed = "https://api.github.com/repos/ch-b-dev/cactus-desktop/releases/latest";

    // tools/sign-installer.sh has the other half of this key
    private const string PublicKey =
        "MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAEWxnsShlBrxhCKi74QQF48VKJ3vSf+SWLg2RHG35OT67IYGy8fpIut6zf/OuW2L3PMXvTPSW6AGpGIYL/O8w16w==";

    public static UpdateService Create(AppFolders folders, HttpClient client, Func<string, bool> install) => new(
        new UpdateSource(new Uri(Feed), PublicKey, folders.Updates, InstalledVersion, IsInstalled), client,
        path => FileVersionInfo.GetVersionInfo(path).ProductVersion, install);

    public static Version InstalledVersion { get; } = Release.ParseVersion(Assembly.GetExecutingAssembly().GetName().Version?.ToString())!;

    // The uninstaller is only there after an installation
    private static bool IsInstalled { get; } = File.Exists(Path.Combine(AppContext.BaseDirectory, "unins000.exe"));

    /// <summary>The installer waits until Cactus has closed and opens it again. The names are the same as in installer/cactus.iss.</summary>
    public static void Start(string installer, AppFolders folders)
    {
        var start = new ProcessStartInfo(installer) { UseShellExecute = false };
        foreach (var argument in new[] { "/SILENT", "/SUPPRESSMSGBOXES", "/NORESTART", "/RELAUNCH" }) start.ArgumentList.Add(argument);
        if (folders != AppFolders.Default) start.ArgumentList.Add("/DATAFOLDER=" + Path.TrimEndingDirectorySeparator(folders.Root));
        using var process = Process.Start(start);
    }
}
