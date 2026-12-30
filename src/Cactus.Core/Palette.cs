using System.Globalization;

namespace Cactus.Core;

public readonly record struct Rgb(byte R, byte G, byte B)
{
    public static readonly Rgb Black = new(0, 0, 0);
    public static readonly Rgb White = new(255, 255, 255);

    /// <param name="hex">Six digits without #.</param>
    public static Rgb Parse(string hex)
    {
        var value = int.Parse(hex, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture);
        return new Rgb((byte)(value >> 16), (byte)(value >> 8), (byte)value);
    }

    /// <param name="amount">0 keeps this color, 1 gives the other one.</param>
    public Rgb Mix(Rgb other, double amount) => new(Mix(R, other.R, amount), Mix(G, other.G, amount), Mix(B, other.B, amount));

    /// <summary>Black or white, whichever is easier to read on this color.</summary>
    public Rgb TextColor => ContrastWith(White) >= ContrastWith(Black) ? White : Black;

    /// <summary>The contrast from 1 to 21, as defined by WCAG.</summary>
    public double ContrastWith(Rgb other)
    {
        var (a, b) = (Luminance(), other.Luminance());
        return (Math.Max(a, b) + 0.05) / (Math.Min(a, b) + 0.05);
    }

    private double Luminance() => 0.2126 * Linear(R) + 0.7152 * Linear(G) + 0.0722 * Linear(B);

    private static double Linear(byte part)
    {
        var value = part / 255.0;
        return value <= 0.04045 ? value / 12.92 : Math.Pow((value + 0.055) / 1.055, 2.4);
    }

    private static byte Mix(byte from, byte to, double amount) => (byte)Math.Round(from + (to - from) * amount);
}

/// <summary>A color the user can choose. <paramref name="Hex"/> is the version for the dark theme.</summary>
public sealed record AccentColor(string Id, string Name, string Hex)
{
    public static readonly AccentColor Cactus = new("CACTUS", "Cactus green", "3DDC74");

    public static IReadOnlyList<AccentColor> All { get; } =
    [
        Cactus,
        new("TEAL", "Teal", "2DD4BF"),
        new("SKY", "Sky", "5BB8FF"),
        new("VIOLET", "Violet", "B49CFF"),
        new("FLOWER", "Cactus flower", "FF8FC0"),
        new("CORAL", "Coral", "FF8A75"),
        new("SAND", "Sand", "F2C14E")
    ];

    public static AccentColor FromId(string? id) => All.FirstOrDefault(color => color.Id == id) ?? Cactus;
}

/// <summary>The shades of one accent color that the interface needs.</summary>
public sealed record Palette(Rgb Accent, Rgb OnAccent, Rgb Container, Rgb OnContainer)
{
    public static Palette Create(AccentColor color, bool dark)
    {
        var accent = Rgb.Parse(color.Hex);
        return dark
            ? new Palette(accent, accent.Mix(Rgb.Black, 0.85), accent.Mix(Rgb.Black, 0.7), accent.Mix(Rgb.White, 0.75))
            : new Palette(accent.Mix(Rgb.Black, 0.5), Rgb.White, accent.Mix(Rgb.White, 0.75), accent.Mix(Rgb.Black, 0.8));
    }
}
