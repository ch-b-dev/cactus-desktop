namespace Cactus.Core;

/// <summary>Google may refuse sign-in in browsers that are part of another app. Cactus tells the user and never works around it.</summary>
public static class GoogleSignIn
{
    public const string AccountPage = "https://accounts.google.com/";

    /// <summary>True on the page that says "This browser or app may not be secure".</summary>
    public static bool IsRefused(string? url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri) &&
        uri.Scheme == Uri.UriSchemeHttps &&
        uri.Host == "accounts.google.com" &&
        uri.AbsolutePath.Contains("/signin/rejected", StringComparison.OrdinalIgnoreCase);
}
