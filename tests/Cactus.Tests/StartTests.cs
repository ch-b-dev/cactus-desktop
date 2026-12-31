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

    [Theory]
    [InlineData(new[] { "--app", "https://example.com/" }, null, "https://example.com/")]
    [InlineData(new[] { "--data-folder=C:\\x", "--app", "https://example.com/a" }, "C:\\x", "https://example.com/a")]
    [InlineData(new[] { "--app", "https://example.com/", "--data-folder=C:\\evil" }, null, "https://example.com/")]
    [InlineData(new[] { "--app", "file:///C:/Windows/win.ini" }, null, null)]
    [InlineData(new[] { "--app" }, null, null)]
    [InlineData(new[] { "--link", "--app", "https://example.com/" }, null, null)]
    public void CommandLineOfApps(string[] args, string? folder, string? app)
    {
        var options = StartOptions.Parse(args);
        Assert.Equal(new StartOptions(folder, null, app), options);
        Assert.Equal(app, StartOptions.ParseRequest(options.Request).App);
    }

    [Theory]
    [InlineData("app javascript:alert(1)")]
    [InlineData("app ")]
    [InlineData("--app https://example.com/")]
    public void OtherRequestsOnlyOpenAWindow(string text) => Assert.Equal(new StartOptions(null, null), StartOptions.ParseRequest(text));

    [Fact]
    public async Task AShortcutOnTheDesktopStartsItsSite() => await InterfaceThread.RunAsync(async () =>
    {
        var folder = Directory.CreateTempSubdirectory("cactus-apps-").FullName;
        var desktop = DesktopApps.Desktop;
        try
        {
            DesktopApps.Desktop = Directory.CreateDirectory(Path.Combine(folder, "desk")).FullName;
            var folders = new AppFolders(Path.Combine(folder, "my data"));
            var logo = System.Windows.Media.Imaging.BitmapSource.Create(100, 50, 96, 96, System.Windows.Media.PixelFormats.Bgr32, null, new byte[100 * 50 * 4], 400);
            var path = DesktopApps.Create("https://example.com/a?b=c&d", "Mail: \"new\"", logo, folders);
            Assert.Equal(Path.Combine(DesktopApps.Desktop, "Mail new.lnk"), path);
            Assert.Equal("Mail new (2).lnk", Path.GetFileName(DesktopApps.Create("https://example.com/", "Mail new", null, folders)));
            Assert.Null(DesktopApps.Create("file:///C:/x.exe", "bad", null, folders));

            // Windows itself has to read it
            dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell")!)!;
            var link = shell.CreateShortcut(path);
            Assert.Equal(Environment.ProcessPath, (string)link.TargetPath, ignoreCase: true);
            Assert.Equal($"\"--data-folder={folders.Root}\" --app \"https://example.com/a?b=c&d\"", (string)link.Arguments);
            var icon = Assert.Single(Directory.GetFiles(folders.Apps));
            Assert.Equal(icon + ",0", (string)link.IconLocation);
            var sizes = System.Windows.Media.Imaging.BitmapDecoder.Create(new MemoryStream(File.ReadAllBytes(icon)), default, System.Windows.Media.Imaging.BitmapCacheOption.OnLoad).Frames;
            Assert.Equal([16, 24, 32, 48, 64], sizes.Select(frame => frame.PixelWidth));
        }
        finally
        {
            DesktopApps.Desktop = desktop;
            Directory.Delete(folder, recursive: true);
        }
        await Task.CompletedTask;
    });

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
