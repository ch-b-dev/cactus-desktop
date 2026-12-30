using Microsoft.Web.WebView2.Core;

namespace Cactus.Browser;

/// <summary>The one WebView2 environment that all pages share, with its data on disk.</summary>
public sealed class BrowserEnvironment
{
    private const string ProfileName = "Default";

    private BrowserEnvironment(CoreWebView2Environment core) => Core = core;

    public CoreWebView2Environment Core { get; }

    /// <param name="engineArguments">Only for tests, for example to send addresses to a local server.</param>
    /// <exception cref="WebView2RuntimeNotFoundException">WebView2 isn't installed.</exception>
    public static async Task<BrowserEnvironment> CreateAsync(string dataFolder, string? engineArguments = null)
    {
        Directory.CreateDirectory(dataFolder);
        var options = new CoreWebView2EnvironmentOptions
        {
            // Crash reports stay on this PC instead of going to Microsoft
            IsCustomCrashReportingEnabled = true,
            AdditionalBrowserArguments = engineArguments,
            // Microsoft's own tracking protection also limits the cookies of known trackers
            EnableTrackingPrevention = true
        };
        return new BrowserEnvironment(await CoreWebView2Environment.CreateAsync(null, dataFolder, options));
    }

    /// <summary>
    /// Normal pages keep their cookies after a restart. Private pages share cookies and storage in memory only with
    /// each other, and the engine forgets them when the last private page closes.
    /// </summary>
    public CoreWebView2ControllerOptions CreatePageOptions(bool isPrivate = false)
    {
        var options = Core.CreateCoreWebView2ControllerOptions();
        options.ProfileName = ProfileName;
        options.IsInPrivateModeEnabled = isPrivate;
        return options;
    }

    /// <summary>
    /// Closes every way from a web page into the app. The user agent is left alone on purpose: sites, Google
    /// among them, must be able to see what this browser is.
    /// </summary>
    public static void Secure(CoreWebView2 core)
    {
        // WebView2 would offer a way past a bad certificate. Cactus has none, like on Android.
        core.ServerCertificateErrorDetected += (_, e) => e.Action = CoreWebView2ServerCertificateErrorAction.Cancel;

        var settings = core.Settings;
        settings.AreHostObjectsAllowed = false;
        settings.IsWebMessageEnabled = false;
        // Microsoft Defender SmartScreen warns about dangerous sites and downloads
        settings.IsReputationCheckingRequired = true;
        settings.IsPasswordAutosaveEnabled = false;
        settings.IsGeneralAutofillEnabled = false;
    }
}
