using Cactus.Browser;
using Cactus.Core;

namespace Cactus.Tests;

public sealed class SecurityTests
{
    [Theory]
    [InlineData("http://example.com/a?b=c#d", "https://example.com/a?b=c#d")]
    [InlineData("HTTP://Example.com", "https://example.com/")]
    [InlineData("http://example.com:80/", "https://example.com/")]
    [InlineData("https://example.com/", null)]
    [InlineData("http://example.com:8080/", null)]
    [InlineData("http://localhost/", null)]
    [InlineData("http://127.0.0.1/", null)]
    [InlineData("http://192.168.1.1/", null)]
    [InlineData("http://[fe80::1]/", null)]
    [InlineData("http://router/", null)]
    [InlineData("http://printer.local/", null)]
    [InlineData("http://nas.home.arpa/", null)]
    [InlineData("about:blank", null)]
    [InlineData("", null)]
    public void EncryptedAddresses(string url, string? better) => Assert.Equal(better, HttpsUpgrade.For(url));

    [Fact]
    public void ExceptionsAreForOneSiteAndNotSharedWithPrivateWindows()
    {
        var https = new HttpsFirst();
        https.Allow("http://old.example/page", isPrivate: true);
        Assert.Null(https.Upgrade("http://old.example/other", isPrivate: true));
        Assert.NotNull(https.Upgrade("http://old.example/", isPrivate: false));
        Assert.NotNull(https.Upgrade("http://www.old.example/", isPrivate: true));
        https.ForgetPrivate();
        Assert.NotNull(https.Upgrade("http://old.example/", isPrivate: true));
        https.IsEnabled = false;
        Assert.Null(https.Upgrade("http://old.example/", isPrivate: false));
    }

    [Theory]
    [InlineData("mailto:a@b.c", true)]
    [InlineData("tel:123", true)]
    [InlineData("zoommtg://join", true)]
    [InlineData("ms-msdt:x", false)]
    [InlineData("MS-MSDT:x", false)]
    [InlineData("search-ms:x", false)]
    [InlineData("file:///C:/x", false)]
    [InlineData("shell:x", false)]
    [InlineData("nothing", false)]
    public void LinksToOtherApps(string url, bool allowed) => Assert.Equal(allowed, ExternalLinks.IsAllowed(url));

    [Theory]
    [InlineData("google.com", true)]
    [InlineData("mail.google.com", true)]
    [InlineData("google.co.uk", true)]
    [InlineData("accounts.google.de", true)]
    [InlineData("m.youtube.com", true)]
    [InlineData("notgoogle.com", false)]
    [InlineData("google.evil.com", false)]
    [InlineData("example.com", false)]
    public void SitesOfGoogle(string domain, bool isGoogle) => Assert.Equal(isGoogle, SiteData.IsGoogle(domain));

    [Fact]
    public void AQuestionIsAnsweredOnce()
    {
        var answers = new List<bool?>();
        var question = new PermissionQuestion("https://a.example", SitePermission.Camera, answers.Add);
        question.Answer(false);
        question.Answer(true);
        Assert.Equal([false], answers);
    }

    [Fact]
    public void EveryPermissionHasAKindInTheEngine() => Assert.All(
        Enum.GetValues<SitePermission>(), permission => Assert.Equal(permission, PermissionKinds.ToPermission(PermissionKinds.ToKind(permission))));
}
