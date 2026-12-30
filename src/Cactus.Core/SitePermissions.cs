namespace Cactus.Core;

/// <summary>Things a site may only do when the user agrees.</summary>
public enum SitePermission
{
    Camera,
    Microphone,
    Location,
    Notifications,
    Clipboard,
    Files,
    Downloads,
    Midi,
    Fonts,
    Windows
}

/// <summary>A decision that the engine remembers.</summary>
public sealed record SavedPermission(string Origin, SitePermission Permission, bool IsAllowed);

/// <summary>A site waits for a decision. Null means that the user didn't decide, so the site can ask again later.</summary>
public sealed class PermissionQuestion(string origin, SitePermission permission, Action<bool?> decide)
{
    private bool isAnswered;

    public string Origin => origin;
    public SitePermission Permission => permission;

    public void Answer(bool? allow)
    {
        if (isAnswered) return;
        isAnswered = true;
        decide(allow);
    }
}

public static class SitePermissionText
{
    /// <summary>For a sentence that starts with the name of the site and "wants to".</summary>
    public static string Request(SitePermission permission) => permission switch
    {
        SitePermission.Camera => "use your camera",
        SitePermission.Microphone => "use your microphone",
        SitePermission.Location => "know where you are",
        SitePermission.Notifications => "show notifications",
        SitePermission.Clipboard => "read what you copied",
        SitePermission.Files => "change files on this PC",
        SitePermission.Downloads => "download several files",
        SitePermission.Midi => "control your MIDI devices",
        SitePermission.Fonts => "see which fonts you have",
        _ => "place windows on your screens"
    };

    public static string Name(SitePermission permission) => permission switch
    {
        SitePermission.Files => "Change files",
        SitePermission.Downloads => "Several downloads",
        SitePermission.Midi => "MIDI devices",
        SitePermission.Windows => "Place windows",
        _ => permission.ToString()
    };
}

/// <summary>What the engine keeps about sites: cookies, storage and permissions.</summary>
public interface ISiteData
{
    Task<IReadOnlyList<SavedPermission>> GetPermissionsAsync();

    /// <summary>The site has to ask again.</summary>
    Task ForgetPermissionAsync(SavedPermission permission);

    /// <summary>Deletes the cookies and the storage of the site of this page.</summary>
    Task ClearSiteAsync(string url);

    /// <summary>Signs out of Google on this PC and deletes what its sites saved.</summary>
    Task ClearGoogleAsync();

    /// <summary>Deletes all cookies, all storage and the cache.</summary>
    Task ClearAllAsync();
}
