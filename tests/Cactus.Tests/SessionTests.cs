using Cactus.Core;
using Cactus.Core.Storage;
using Cactus.Core.Tabs;
using Microsoft.Data.Sqlite;

namespace Cactus.Tests;

public sealed class SessionTests : IDisposable
{
    private static readonly TabState Two = new(
        [new(1, "https://a/", "A'); DROP TABLE tabs;--", null, 5), new(2, StartPage.Url, "", 1)],
        [new(5, "Ünï 🌵", 3, true)], 2);

    private static readonly TabState One = new([new(9, "https://b/", "B")], [], 9);

    private readonly string folder = Directory.CreateTempSubdirectory("cactus-session-").FullName;

    private string Database => Path.Combine(folder, "browser.db");

    public void Dispose() => Directory.Delete(folder, recursive: true);

    private async Task<SessionService> OpenAsync(int delay = 0)
    {
        var service = new SessionService(Database, TimeSpan.FromMilliseconds(delay));
        await service.LoadAsync();
        return service;
    }

    private static async Task<List<SavedWindow>> LoadAsync(string path) =>
        [.. await new SessionService(path, TimeSpan.Zero).LoadAsync()];

    [Fact]
    public async Task WindowsTabsAndGroupsSurviveARestart()
    {
        var service = await OpenAsync();
        service.Save(100, Two);
        service.Save(101, One);
        await service.FlushAsync();
        var windows = await LoadAsync(Database);
        Assert.Equal([100, 101], windows.Select(window => window.Id));
        var restored = new TabList(new IdSource(200), windows[0].Tabs).State;
        Assert.Equal(Two.Tabs, restored.Tabs);
        Assert.Equal(Two.Groups, restored.Groups);
        Assert.Equal(Two.SelectedId, restored.SelectedId);
    }

    [Fact]
    public async Task AClosedWindowIsForgotten()
    {
        var service = await OpenAsync();
        service.Save(100, Two);
        service.Save(101, One);
        service.Save(100, null);
        await service.FlushAsync();
        Assert.Equal(101, Assert.Single(await LoadAsync(Database)).Id);
    }

    [Fact]
    public async Task FlushDoesNotWaitForTheDelay()
    {
        var service = await OpenAsync(delay: 60_000);
        service.Save(100, One);
        await service.FlushAsync().WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        Assert.Single(await LoadAsync(Database));
        service.Save(100, Two);
        await service.FlushAsync().WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        Assert.Equal(2, Assert.Single(await LoadAsync(Database)).Tabs.Tabs.Count);
    }

    [Fact]
    public async Task ManyChangesEndWithTheLastOne()
    {
        var service = await OpenAsync(delay: 1);
        for (var i = 0; i < 300; i++)
        {
            service.Save(1, new TabState([new(1, $"https://a/{i}", "")], [], 1));
            if (i % 50 == 0) await Task.Delay(5, TestContext.Current.CancellationToken);
        }
        await service.FlushAsync();
        Assert.Equal("https://a/299", (await LoadAsync(Database))[0].Tabs.Tabs[0].Url);
    }

    [Fact]
    public async Task ADamagedFileIsSetAside()
    {
        await File.WriteAllTextAsync(Database, new string('x', 5000), TestContext.Current.CancellationToken);
        var service = await OpenAsync();
        Assert.True(service.IsAvailable);
        Assert.True(File.Exists(Database + ".damaged"));
        service.Save(1, One);
        await service.FlushAsync();
        Assert.Single(await LoadAsync(Database));
    }

    [Fact]
    public async Task AFileFromANewerVersionIsNotTouched()
    {
        await using (var db = new SqliteConnection($"Data Source={Database};Pooling=False"))
        {
            db.Open();
            using var command = db.CreateCommand();
            command.CommandText = "CREATE TABLE future (x); PRAGMA user_version = 99";
            command.ExecuteNonQuery();
        }
        var before = await File.ReadAllBytesAsync(Database, TestContext.Current.CancellationToken);
        var service = await OpenAsync();
        Assert.False(service.IsAvailable);
        service.Save(1, One);
        await service.FlushAsync();
        Assert.Equal(before, await File.ReadAllBytesAsync(Database, TestContext.Current.CancellationToken));
    }
}
