using System.Text.Json;
using Cactus.AdBlock;
using Cactus.Core;
using Microsoft.Web.WebView2.Core;

namespace Cactus.Browser;

/// <summary>
/// Works on the profile of a page, so in a private window it only touches the private data. Cookies are only looked at
/// to delete them: their values are never read, kept or shown.
/// </summary>
/// <param name="getPage">A page whose engine is running.</param>
public sealed class SiteData(Func<Task<WebViewPage>> getPage) : ISiteData
{
    private static readonly string[] GoogleSites =
        ["youtube.com", "youtube-nocookie.com", "gmail.com", "googleusercontent.com", "googleapis.com", "gstatic.com", "ggpht.com", "withgoogle.com"];

    private static readonly string[] GoogleOrigins =
    [
        "https://www.google.com", "https://accounts.google.com", "https://myaccount.google.com", "https://mail.google.com",
        "https://drive.google.com", "https://docs.google.com", "https://photos.google.com", "https://calendar.google.com",
        "https://contacts.google.com", "https://meet.google.com", "https://chat.google.com", "https://maps.google.com",
        "https://ogs.google.com", "https://www.youtube.com", "https://m.youtube.com", "https://music.youtube.com", "https://studio.youtube.com"
    ];

    public async Task<IReadOnlyList<SavedPermission>> GetPermissionsAsync()
    {
        if ((await getPage()).View.CoreWebView2 is not { } core) return [];
        var saved = await core.Profile.GetNonDefaultPermissionSettingsAsync();
        return
        [
            .. from setting in saved
               let permission = PermissionKinds.ToPermission(setting.PermissionKind)
               where permission is not null && setting.PermissionState != CoreWebView2PermissionState.Default
               select new SavedPermission(setting.PermissionOrigin, permission.Value, setting.PermissionState == CoreWebView2PermissionState.Allow)
        ];
    }

    public async Task ForgetPermissionAsync(SavedPermission permission)
    {
        if ((await getPage()).View.CoreWebView2 is not { } core) return;
        await core.Profile.SetPermissionStateAsync(
            PermissionKinds.ToKind(permission.Permission), permission.Origin, CoreWebView2PermissionState.Default);
    }

    public async Task ClearSiteAsync(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || (await getPage()).View.CoreWebView2 is not { } core) return;
        var owner = AdBlocker.OwnerOf(url);
        await DeleteCookiesAsync(core, domain => AdBlocker.Covers(owner, domain));
        var origins = new[] { uri.GetLeftPart(UriPartial.Authority), $"https://{owner}", $"https://www.{owner}" };
        await ClearStorageAsync(core, origins.Distinct());
    }

    public async Task ClearGoogleAsync()
    {
        if ((await getPage()).View.CoreWebView2 is not { } core) return;
        await DeleteCookiesAsync(core, IsGoogle);
        await ClearStorageAsync(core, GoogleOrigins);
    }

    public async Task ClearAllAsync()
    {
        if ((await getPage()).View.CoreWebView2 is not { } core) return;
        await core.Profile.ClearBrowsingDataAsync(CoreWebView2BrowsingDataKinds.AllSite | CoreWebView2BrowsingDataKinds.DiskCache);
    }

    /// <summary>True for google.com, for its countries such as google.co.uk, and for its other sites.</summary>
    internal static bool IsGoogle(string domain)
    {
        var owner = AdBlocker.OwnerOf("https://" + domain);
        return owner.StartsWith("google.", StringComparison.Ordinal) || GoogleSites.Contains(owner);
    }

    private static async Task DeleteCookiesAsync(CoreWebView2 core, Func<string, bool> isWanted)
    {
        var manager = core.CookieManager;
        foreach (var cookie in await manager.GetCookiesAsync(""))
        {
            if (isWanted(cookie.Domain.TrimStart('.').ToLowerInvariant())) manager.DeleteCookie(cookie);
        }
    }

    private static async Task ClearStorageAsync(CoreWebView2 core, IEnumerable<string> origins)
    {
        foreach (var origin in origins)
            await core.CallDevToolsProtocolMethodAsync("Storage.clearDataForOrigin", JsonSerializer.Serialize(new { origin, storageTypes = "all" }));
    }
}

internal static class PermissionKinds
{
    private static readonly Dictionary<CoreWebView2PermissionKind, SitePermission> Known = new()
    {
        [CoreWebView2PermissionKind.Camera] = SitePermission.Camera,
        [CoreWebView2PermissionKind.Microphone] = SitePermission.Microphone,
        [CoreWebView2PermissionKind.Geolocation] = SitePermission.Location,
        [CoreWebView2PermissionKind.Notifications] = SitePermission.Notifications,
        [CoreWebView2PermissionKind.ClipboardRead] = SitePermission.Clipboard,
        [CoreWebView2PermissionKind.FileReadWrite] = SitePermission.Files,
        [CoreWebView2PermissionKind.MultipleAutomaticDownloads] = SitePermission.Downloads,
        [CoreWebView2PermissionKind.MidiSystemExclusiveMessages] = SitePermission.Midi,
        [CoreWebView2PermissionKind.LocalFonts] = SitePermission.Fonts,
        [CoreWebView2PermissionKind.WindowManagement] = SitePermission.Windows
    };

    /// <summary>Null for things that the engine decides by itself, such as playing videos without a click.</summary>
    public static SitePermission? ToPermission(CoreWebView2PermissionKind kind) => Known.TryGetValue(kind, out var found) ? found : null;

    public static CoreWebView2PermissionKind ToKind(SitePermission permission) => Known.First(pair => pair.Value == permission).Key;
}
