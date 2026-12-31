using Cactus.Core;

namespace Cactus.Tests;

public sealed class MouseGestureTests
{
    [Theory]
    [InlineData(-200, 10, MouseGesture.Back)]
    [InlineData(200, -40, MouseGesture.Forward)]
    [InlineData(20, -120, MouseGesture.PreviousTab)]
    [InlineData(-20, 120, MouseGesture.NextTab)]
    // A right click with a shaking hand
    [InlineData(-30, 5, MouseGesture.None)]
    // Between two directions
    [InlineData(-150, 140, MouseGesture.None)]
    [InlineData(0, 0, MouseGesture.None)]
    public void OnlyClearWaysCount(double x, double y, MouseGesture expected) => Assert.Equal(expected, MouseGestures.Recognize(x, y));
}
