namespace Cactus.Core;

public enum MouseGesture
{
    None,
    Back,
    Forward,
    PreviousTab,
    NextTab
}

public static class MouseGestures
{
    // Shorter ways happen by accident on a right click
    private const double MinWay = 80;

    // How much clearer one direction has to be than the other
    private const double Clearly = 1.5;

    /// <summary>What a straight way of the mouse with the right button means.</summary>
    /// <param name="x">To the right, in pixels of a normal screen.</param>
    /// <param name="y">Down.</param>
    public static MouseGesture Recognize(double x, double y)
    {
        var (wide, high) = (Math.Abs(x), Math.Abs(y));
        if (wide >= MinWay && wide >= high * Clearly) return x < 0 ? MouseGesture.Back : MouseGesture.Forward;
        if (high >= MinWay && high >= wide * Clearly) return y < 0 ? MouseGesture.PreviousTab : MouseGesture.NextTab;
        return MouseGesture.None;
    }
}
