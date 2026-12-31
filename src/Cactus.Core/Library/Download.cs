namespace Cactus.Core.Library;

/// <summary>The numbers are saved, so they must not change.</summary>
public enum DownloadState
{
    Running = 0,
    Paused = 1,
    Done = 2,
    Failed = 3,
    Cancelled = 4,

    /// <summary>The safety check of Windows or WebView2 refused the file.</summary>
    Blocked = 5
}

/// <param name="Total">In bytes, or -1 when the server didn't say.</param>
/// <param name="Started">In milliseconds since 1970.</param>
/// <param name="IsHeld">The file is there, but the safety check wants the user to decide. It isn't saved.</param>
/// <param name="IsWaiting">The connection broke, and the download goes on when it is back. It isn't saved.</param>
/// <param name="IsPrivate">Only in memory, and forgotten with the last private window.</param>
public sealed record Download(
    long Id, string Url, string Path, DownloadState State, long Received, long Total, long Started, bool IsPrivate = false, bool IsHeld = false, bool IsWaiting = false)
{
    // Windows runs these, so they aren't opened with a single click
    private static readonly HashSet<string> Programs = new(StringComparer.OrdinalIgnoreCase)
    {
        ".appinstaller", ".application", ".appref-ms", ".appx", ".appxbundle", ".bat", ".chm", ".cmd", ".com", ".cpl", ".diagcab",
        ".exe", ".gadget", ".hta", ".img", ".inf", ".iso", ".jar", ".js", ".jse", ".lnk", ".msc", ".msi", ".msix", ".msixbundle",
        ".msp", ".mst", ".pif", ".ps1", ".psm1", ".py", ".pyw", ".rdp", ".reg", ".scf", ".scr", ".search-ms", ".settingcontent-ms",
        ".sys", ".theme", ".url", ".vbe", ".vbs", ".vhd", ".vhdx", ".wsf", ".wsh", ".xll"
    };

    public string FileName => System.IO.Path.GetFileName(Path);

    public bool IsActive => State is DownloadState.Running or DownloadState.Paused;

    /// <summary>The file can do things on this PC when it is opened. Cactus only shows it in its folder.</summary>
    public bool IsProgram => Programs.Contains(System.IO.Path.GetExtension(Path.TrimEnd('.', ' ')));
}
