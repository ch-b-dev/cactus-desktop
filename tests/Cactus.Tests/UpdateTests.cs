using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using Cactus.Core.Updates;

namespace Cactus.Tests;

public sealed class UpdateTests : IDisposable
{
    private const string Feed = "https://api.example/latest";
    private const string Setup = "https://files.example/setup.exe";
    private readonly string folder = Path.Combine(Path.GetTempPath(), $"cactus-update-{Guid.NewGuid():N}");
    private readonly ECDsa key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    private readonly FakeWeb web = new();
    private readonly List<string> installed = [];
    private string fileVersion = "0.8.0 ";
    private bool userAgrees = true;

    public void Dispose()
    {
        key.Dispose();
        if (Directory.Exists(folder)) Directory.Delete(folder, true);
    }

    private UpdateService Make(string current = "0.7.1", bool isSupported = true) => new(
        new UpdateSource(new Uri(Feed), Convert.ToBase64String(key.ExportSubjectPublicKeyInfo()), folder, Version.Parse(current), isSupported),
        new HttpClient(web), _ => fileVersion, path =>
        {
            Assert.Equal("the installer", File.ReadAllText(path));
            installed.Add(Path.GetFileName(path));
            return userAgrees;
        });

    private void Publish(string version = "0.8.0", string content = "the installer", string scheme = "https")
    {
        var name = $"Cactus-Desktop-{version}-setup.exe";
        web.Answers[Feed] = Encoding.UTF8.GetBytes(
            $$"""{"tag_name":"v{{version}}","assets":[{"name":"{{name}}","browser_download_url":"{{Setup.Replace("https", scheme)}}"},{"name":"{{name}}.sig","browser_download_url":"{{Setup}}.sig"}]}""");
        web.Answers[Setup] = Encoding.UTF8.GetBytes(content);
        web.Answers[Setup + ".sig"] = key.SignData(Encoding.UTF8.GetBytes("the installer"), HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence);
    }

    [Theory]
    [InlineData("0.7.1", UpdateStatus.UpToDate)]
    [InlineData("0.7.0", UpdateStatus.UpToDate)]
    [InlineData("0.7.2", UpdateStatus.Available)]
    [InlineData("0.10.0", UpdateStatus.Available)]
    public async Task FindsOnlyNewerVersions(string version, UpdateStatus expected)
    {
        Publish(version);
        var updates = Make();
        await updates.CheckAsync();
        Assert.Equal(expected, updates.State.Status);
    }

    [Fact]
    public async Task InstallsAGenuineUpdate()
    {
        Publish();
        var updates = Make();
        await updates.CheckAsync();
        await updates.InstallAsync();
        Assert.Equal(["Cactus-Desktop-0.8.0-setup.exe"], installed);
    }

    [Fact]
    public async Task AChangedFileIsRefusedAndDeleted()
    {
        Publish(content: "something evil");
        await ExpectRefusalAsync();
    }

    [Fact]
    public async Task AnotherKeyIsRefused()
    {
        Publish();
        using var other = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        web.Answers[Setup + ".sig"] = other.SignData(web.Answers[Setup], HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence);
        await ExpectRefusalAsync();
        web.Answers[Setup + ".sig"] = [1, 2, 3];
        await ExpectRefusalAsync();
    }

    /// <summary>Somebody could offer an old installer, which has a real signature, as a new version.</summary>
    [Fact]
    public async Task AnOldInstallerWithANewNameIsRefused()
    {
        Publish();
        fileVersion = "0.7.0";
        await ExpectRefusalAsync();
    }

    private async Task ExpectRefusalAsync()
    {
        var updates = Make();
        await updates.CheckAsync();
        await updates.InstallAsync();
        Assert.Equal(UpdateStatus.InstallFailed, updates.State.Status);
        Assert.Empty(installed);
        Assert.False(Directory.Exists(folder));
    }

    [Fact]
    public async Task TheUserCanWait()
    {
        Publish();
        userAgrees = false;
        var updates = Make();
        await updates.CheckAsync();
        await updates.InstallAsync();
        Assert.Equal(UpdateStatus.Available, updates.State.Status);
    }

    [Fact]
    public async Task WithoutANetworkOnlyAnAskedCheckComplains()
    {
        var updates = Make();
        await updates.CheckAsync(quietly: true);
        Assert.Equal(UpdateStatus.Idle, updates.State.Status);
        await updates.CheckAsync();
        Assert.Equal(UpdateStatus.CheckFailed, updates.State.Status);
        Publish();
        await updates.CheckAsync();
        web.Answers.Remove(Setup);
        await updates.InstallAsync();
        Assert.Equal(UpdateStatus.InstallFailed, updates.State.Status);
    }

    [Fact]
    public async Task WithoutAnInstallationNothingIsAsked()
    {
        Publish();
        var updates = Make(isSupported: false);
        await updates.CheckAsync();
        await updates.KeepUpToDateAsync(() => true, TestContext.Current.CancellationToken);
        Assert.Empty(web.Asked);
    }

    [Fact]
    public void ReleasesWithoutAProperInstallerAreIgnored()
    {
        Publish(scheme: "http");
        Assert.Null(Release.Parse(Encoding.UTF8.GetString(web.Answers[Feed])));
        foreach (var json in new[] { "", "[]", "{}", """{"tag_name":"v1.0.0","assets":[]}""", """{"tag_name":"../x","assets":[]}""", """{"tag_name":1}""" })
            Assert.Null(Release.Parse(json));
    }
}
