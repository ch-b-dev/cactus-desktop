namespace Cactus.Core;

/// <summary>What the command line asks for.</summary>
/// <param name="DataFolder">Null for the normal folder.</param>
/// <param name="Link">A web address to open, or null.</param>
/// <param name="App">The address of a site that gets a window of its own, or null.</param>
public sealed record StartOptions(string? DataFolder, string? Link, string? App = null)
{
    // Before the address, when a second process sends it to the first
    private const string AppMark = "app ";

    private const string DataFolderOption = "--data-folder=";

    /// <summary>
    /// Windows starts Cactus with this for a link in another app. The link comes from outside, so nothing after it can
    /// be an option.
    /// </summary>
    public const string LinkOption = "--link";

    /// <summary>The shortcuts on the desktop have this before the address of their site.</summary>
    public const string AppOption = "--app";

    /// <summary>What a second process tells the first. Empty for a new window.</summary>
    public string Request => App is not null ? AppMark + App : Link ?? "";

    public static StartOptions ParseRequest(string text) =>
        text.StartsWith(AppMark, StringComparison.Ordinal) ? new StartOptions(null, null, ToLink(text[AppMark.Length..])) : new StartOptions(null, ToLink(text));

    public static StartOptions Parse(IReadOnlyList<string> args)
    {
        string? folder = null;
        for (var i = 0; i < args.Count; i++)
        {
            if (args[i] == LinkOption) return new StartOptions(folder, i + 1 < args.Count ? ToLink(args[i + 1]) : null);
            if (args[i] == AppOption) return new StartOptions(folder, null, i + 1 < args.Count ? ToLink(args[i + 1]) : null);
            if (args[i].StartsWith(DataFolderOption, StringComparison.Ordinal)) folder = args[i][DataFolderOption.Length..];
            else if (ToLink(args[i]) is { } link) return new StartOptions(folder, link);
        }
        return new StartOptions(folder, null);
    }

    /// <summary>Only web pages may be opened from outside. Null for everything else.</summary>
    public static string? ToLink(string text) =>
        AddressInput.IsWebUrl(text) && Uri.TryCreate(text, UriKind.Absolute, out var uri) && uri.Host.Length > 0 ? uri.AbsoluteUri : null;
}
