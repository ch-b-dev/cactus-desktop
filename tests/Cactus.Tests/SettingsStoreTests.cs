using Cactus.Core;

namespace Cactus.Tests;

public sealed class SettingsStoreTests : IDisposable
{
    private readonly string folder = Directory.CreateTempSubdirectory("cactus-test-").FullName;

    public void Dispose() => Directory.Delete(folder, recursive: true);

    [Fact]
    public async Task SettingsSurviveARestart()
    {
        var path = Path.Combine(folder, "new", "settings.json");
        await new SettingsStore(path).SaveAsync(new AppSettings { SearchEngineId = "GOOGLE" });
        Assert.Equal("Google", (await new SettingsStore(path).LoadAsync()).GetSearchEngine().Name);
        Assert.False(File.Exists(path + ".tmp"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("{ damaged")]
    [InlineData("null")]
    [InlineData("""{"searchEngineId":"UNKNOWN"}""")]
    public async Task UnusableFilesGiveTheDefaults(string? content)
    {
        var path = Path.Combine(folder, "settings.json");
        if (content is not null) await File.WriteAllTextAsync(path, content, TestContext.Current.CancellationToken);
        Assert.Equal(SearchEngine.DuckDuckGo, (await new SettingsStore(path).LoadAsync()).GetSearchEngine());
    }
}
