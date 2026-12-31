namespace Cactus.Core;

/// <summary>The colors of a desert.</summary>
/// <param name="Sky">From the top to the horizon.</param>
/// <param name="Dunes">From the back to the front.</param>
public sealed record Scene(IReadOnlyList<Rgb> Sky, Rgb Sun, IReadOnlyList<Rgb> Dunes, Rgb Cactus)
{
    internal static Scene Parse(string sky, string sun, string dunes, string cactus) =>
        new(ParseAll(sky), Rgb.Parse(sun), ParseAll(dunes), Rgb.Parse(cactus));

    private static Rgb[] ParseAll(string colors) => [.. colors.Split(' ').Select(Rgb.Parse)];
}

/// <summary>The picture behind the start page, the same ones as in Cactus for Android. Without scenes it is empty.</summary>
public sealed record Wallpaper(string Id, string Name, Scene? Dark, Scene? Light)
{
    // The sky starts in the color of the toolbar above it
    public static readonly Wallpaper Dunes = new("DUNES", "Green dunes",
        Scene.Parse("0F0F0F 04150C 0C3A21", "3DDC74", "14613A 0D4427 072615", "051C0F"),
        Scene.Parse("FFFFFF F0FBF3 CDEFD7", "FFF3B8", "AEE0BD 8FD0A3 74C08B", "3F9A5C"));

    public static readonly Wallpaper None = new("NONE", "None", null, null);

    public static IReadOnlyList<Wallpaper> All { get; } =
    [
        Dunes,
        new("SUNSET", "Sunset",
            Scene.Parse("0F0F0F 1B0E14 6B2A1E", "FF9D4D", "8A3B1D 572212 2B110B", "1C0A07"),
            Scene.Parse("FFFFFF FFF4EC FFD9BD", "FFB46B", "F7C49C EFAE80 E39A69", "B5683B")),
        new("NIGHT", "Night",
            Scene.Parse("0F0F0F 070B1C 1B2A5C", "E3E9FF", "253A78 172450 0B1229", "070B1A"),
            Scene.Parse("FFFFFF F1F4FF CBD7FA", "FFFFFF", "B2C3F2 99AEE8 8299DB", "5169B0")),
        None
    ];

    public static Wallpaper FromId(string? id) => All.FirstOrDefault(wallpaper => wallpaper.Id == id) ?? Dunes;

    public Scene? SceneFor(bool dark) => dark ? Dark : Light;
}
