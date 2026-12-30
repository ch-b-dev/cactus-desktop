using Cactus.Core;

namespace Cactus.Tests;

public class GoogleSignInTests
{
    [Theory]
    [InlineData("https://accounts.google.com/v3/signin/rejected?continue=x", true)]
    [InlineData("https://accounts.google.com/signin/rejected", true)]
    [InlineData("https://accounts.google.com/v3/signin/identifier?continue=x", false)]
    [InlineData("https://accounts.google.com/x?next=/signin/rejected", false)]
    [InlineData("https://accounts.google.com.example.com/signin/rejected", false)]
    [InlineData("http://accounts.google.com/signin/rejected", false)]
    [InlineData("about:blank", false)]
    [InlineData(null, false)]
    public void OnlyGooglesOwnPageCounts(string? url, bool refused) => Assert.Equal(refused, GoogleSignIn.IsRefused(url));
}
