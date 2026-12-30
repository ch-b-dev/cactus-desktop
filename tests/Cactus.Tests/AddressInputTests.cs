using Cactus.Core;

namespace Cactus.Tests;

/// <summary>The same cases as AddressInputTest in Cactus for Android.</summary>
public class AddressInputTests
{
    private static readonly SearchEngine Engine = new("TEST", "Test", "https://s/", "https://s/?q=", "");

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void EmptyTextOpensNothing(string typed) => Assert.Null(AddressInput.ToUrl(typed, Engine));

    [Theory]
    // Full addresses stay the same
    [InlineData(" http://example.com/a?b=c ", "http://example.com/a?b=c")]
    [InlineData("HTTPS://Example.com", "HTTPS://Example.com")]
    [InlineData("http://intranet/", "http://intranet/")]
    // Domains get HTTPS
    [InlineData("example.com", "https://example.com")]
    [InlineData("sub.example.co.uk:8443/x?y#z", "https://sub.example.co.uk:8443/x?y#z")]
    [InlineData("münchen.de", "https://münchen.de")]
    [InlineData("xn--mnchen-3ya.de", "https://xn--mnchen-3ya.de")]
    [InlineData("example.xn--p1ai", "https://example.xn--p1ai")]
    // Local addresses get HTTP
    [InlineData("localhost:3000", "http://localhost:3000")]
    [InlineData("192.168.1.1/admin", "http://192.168.1.1/admin")]
    [InlineData("[::1]:8080", "http://[::1]:8080")]
    // Everything else is a search
    [InlineData("cactus", "https://s/?q=cactus")]
    [InlineData("what is example.com", "https://s/?q=what+is+example.com")]
    [InlineData("3.14", "https://s/?q=3.14")]
    [InlineData("a&b=c#", "https://s/?q=a%26b%3Dc%23")]
    [InlineData("me@example.com", "https://s/?q=me%40example.com")]
    [InlineData("999.1.1.1", "https://s/?q=999.1.1.1")]
    [InlineData("http://", "https://s/?q=http%3A%2F%2F")]
    // Unsafe schemes are never opened
    [InlineData("javascript:alert(1)", "https://s/?q=javascript%3Aalert%281%29")]
    [InlineData("file:///C:/Windows", "https://s/?q=file%3A%2F%2F%2FC%3A%2FWindows")]
    [InlineData("ms-settings:", "https://s/?q=ms-settings%3A")]
    public void TypedTextBecomesAnAddress(string typed, string expected) =>
        Assert.Equal(expected, AddressInput.ToUrl(typed, Engine));

    [Fact]
    public void LongTextIsFast()
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        AddressInput.ToUrl(new string('a', 50_000) + "-", Engine);
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(5));
    }
}
