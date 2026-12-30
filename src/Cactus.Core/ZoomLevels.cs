namespace Cactus.Core;

public static class ZoomLevels
{
    private static readonly double[] Levels = [0.25, 0.5, 0.67, 0.75, 0.8, 0.9, 1, 1.1, 1.25, 1.5, 1.75, 2, 2.5, 3, 4, 5];

    // Zooming with the mouse wheel gives values that are slightly off
    private const double Tolerance = 0.005;

    public static double Next(double zoom) => Levels.FirstOrDefault(level => level > zoom + Tolerance, Levels[^1]);

    public static double Previous(double zoom) => Levels.LastOrDefault(level => level < zoom - Tolerance, Levels[0]);
}
