using Cactus.Core;

namespace Cactus.Tests;

public class InterfaceRulesTests
{
    public static TheoryData<string, bool> EveryPalette
    {
        get
        {
            var data = new TheoryData<string, bool>();
            foreach (var color in AccentColor.All)
            {
                data.Add(color.Id, true);
                data.Add(color.Id, false);
            }
            return data;
        }
    }

    [Theory]
    [MemberData(nameof(EveryPalette))]
    public void EveryAccentColorIsReadable(string id, bool dark)
    {
        var palette = Palette.Create(AccentColor.FromId(id), dark);
        var background = dark ? Rgb.Parse("0F0F0F") : Rgb.White;
        Assert.True(palette.Accent.ContrastWith(background) >= 3, "accent on background");
        Assert.True(palette.OnAccent.ContrastWith(palette.Accent) >= 4.5, "text on accent");
        Assert.True(palette.OnContainer.ContrastWith(palette.Container) >= 4.5, "text on container");
    }

    [Fact]
    public void ContrastFollowsTheStandard() => Assert.Equal(21, Rgb.Black.ContrastWith(Rgb.White), 3);

    [Theory]
    [InlineData("https://example.com/", "example.com")]
    [InlineData("https://example.com/a/", "example.com/a/")]
    [InlineData("https://example.com/?q=/", "example.com/?q=/")]
    [InlineData("http://example.com/", "http://example.com/")]
    public void OnlyHttpsIsHiddenInTheAddress(string url, string shown) => Assert.Equal(shown, AddressInput.ToDisplay(url));

    [Theory]
    [InlineData("https://example.com/", false, PageSecurity.Secure)]
    [InlineData("https://example.com/", true, PageSecurity.None)]
    [InlineData("http://example.com/", false, PageSecurity.NotSecure)]
    [InlineData("http://localhost:3000/", false, PageSecurity.None)]
    [InlineData(StartPage.Url, false, PageSecurity.None)]
    [InlineData("", false, PageSecurity.None)]
    public void ThePadlockTellsTheTruth(string url, bool failed, PageSecurity expected) =>
        Assert.Equal(expected, PageSecurityCheck.For(url, failed));

    [Theory]
    [InlineData(1, 1.1, 0.9)]
    [InlineData(1.1000001, 1.25, 1)]
    [InlineData(1.05, 1.1, 1)]
    [InlineData(5, 5, 4)]
    [InlineData(0.25, 0.5, 0.25)]
    public void ZoomGoesStepByStep(double zoom, double next, double previous)
    {
        Assert.Equal(next, ZoomLevels.Next(zoom));
        Assert.Equal(previous, ZoomLevels.Previous(zoom));
    }
}
