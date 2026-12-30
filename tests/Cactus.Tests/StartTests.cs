using Cactus.Core;
using Cactus.Desktop;

namespace Cactus.Tests;

public sealed class StartTests
{
    [Theory]
    [InlineData(new string[0], null, null)]
    [InlineData(new[] { "https://example.com/a b" }, null, "https://example.com/a%20b")]
    [InlineData(new[] { "--data-folder=C:\\x", "http://example.com" }, "C:\\x", "http://example.com/")]
    [InlineData(new[] { "--link", "https://example.com/" }, null, "https://example.com/")]
    [InlineData(new[] { "--data-folder=C:\\x", "--link", "https://example.com/" }, "C:\\x", "https://example.com/")]
    // A link from outside can't bring options along
    [InlineData(new[] { "--link", "https://example.com/", "--data-folder=C:\\evil" }, null, "https://example.com/")]
    [InlineData(new[] { "--link", "--data-folder=C:\\evil" }, null, null)]
    [InlineData(new[] { "--link", "file:///C:/Windows/win.ini" }, null, null)]
    [InlineData(new[] { "--link" }, null, null)]
    [InlineData(new[] { "javascript:alert(1)" }, null, null)]
    [InlineData(new[] { "https://" }, null, null)]
    public void CommandLine(string[] args, string? folder, string? link) => Assert.Equal(new StartOptions(folder, link), StartOptions.Parse(args));

    [Fact]
    public async Task ASecondProcessHandsItsLinkToTheFirst()
    {
        var folder = Guid.NewGuid().ToString();
        using var first = new SingleInstance(folder);
        using var second = new SingleInstance(folder);
        using var other = new SingleInstance(folder + "2");
        Assert.True(first.IsFirst);
        Assert.False(second.IsFirst);
        Assert.True(other.IsFirst);
        var heard = new System.Collections.Concurrent.ConcurrentQueue<string>();
        // The first one can still be starting
        var asking = second.AskFirstAsync("https://example.com/ü");
        var listening = first.ListenAsync(heard.Enqueue);
        Assert.True(await asking);
        Assert.True(await second.AskFirstAsync(null));
        for (var i = 0; i < 100 && heard.Count < 2; i++) await Task.Delay(20, TestContext.Current.CancellationToken);
        Assert.Equal(["https://example.com/ü", ""], heard);
        first.Dispose();
        await listening;
    }

    [Fact]
    public async Task AFirstProcessThatDoesNotAnswerIsNoticed()
    {
        var folder = Guid.NewGuid().ToString();
        using var first = new SingleInstance(folder);
        using var second = new SingleInstance(folder);
        Assert.False(await second.AskFirstAsync(null));
    }

    [Fact]
    public void AnEditedSettingsFileCannotGiveANegativeTime() => Assert.Equal(0, new AppSettings { SleepAfterMinutes = -5 }.SleepAfterMinutes);
}
