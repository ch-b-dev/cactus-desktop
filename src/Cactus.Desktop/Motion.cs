using System.Windows;

namespace Cactus.Desktop;

/// <summary>Animation times. They are zero when animations are turned off in Windows.</summary>
public static class Motion
{
    public static Duration Fast { get; } = For(120);
    public static Duration Normal { get; } = For(200);

    private static Duration For(int milliseconds) =>
        new(TimeSpan.FromMilliseconds(SystemParameters.ClientAreaAnimation ? milliseconds : 0));
}
