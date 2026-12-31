using System.IO;
using System.Net.Http;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Cactus.Core;
using Cactus.Core.Library;

namespace Cactus.Desktop;

/// <summary>
/// The logos of sites. Only those of shortcuts and bookmarks are written to the disk, so the files tell nothing about
/// other sites that were visited. Private windows never add any. Use it on the interface thread.
/// </summary>
/// <param name="folder">Null keeps everything in memory only.</param>
public sealed class SiteIcons(string? folder = null, IconFinder? finder = null)
{
    private const int MaxSize = 128;
    private const int MaxSourceSize = 2048;
    private const string FilePrefix = "site-";

    private readonly Dictionary<string, SiteIcon> icons = [];
    private readonly HashSet<string> saved = [];

    /// <summary>Sites that were asked for their logo since the start.</summary>
    private readonly HashSet<string> asked = [];

    private SettingsService? settings;
    private LibraryService? library;

    // One after the other, so files are written and deleted in the right order
    private Task disk = Task.CompletedTask;

    public event EventHandler? Changed;

    public ImageSource? Get(string url) => SiteName.KeyOf(url) is { } site && icons.TryGetValue(site, out var icon) ? icon.Image : null;

    /// <summary>Reads the saved logos. Works beside the rest of the start.</summary>
    public async Task LoadAsync()
    {
        if (folder is null) return;
        foreach (var (site, icon) in await Task.Run(() => Read(folder)))
        {
            icons.TryAdd(site, icon);
            saved.Add(site);
        }
    }

    /// <summary>From now on, the logos follow the shortcuts and bookmarks.</summary>
    public void Follow(SettingsService settings, LibraryService library)
    {
        this.settings = settings;
        this.library = library;
        var shortcuts = settings.Current.Shortcuts;
        settings.Changed += (_, _) =>
        {
            if (ReferenceEquals(settings.Current.Shortcuts, shortcuts)) return;
            shortcuts = settings.Current.Shortcuts;
            Update();
        };
        library.BookmarksChanged += (_, _) => SaveWanted();
        Update();

        void Update()
        {
            SaveWanted();
            FindMissing(shortcuts);
        }
    }

    /// <summary>The logo that a visited page has.</summary>
    public void Add(string url, byte[] file)
    {
        if (SiteName.KeyOf(url) is { } site && SiteIcon.Decode(file) is { } icon) Add(site, icon);
    }

    /// <summary>The logo in a good size. Asks the site for a bigger one when the known one is small.</summary>
    public async Task<BitmapSource?> FindAsync(string url)
    {
        const int goodSize = 96;
        var known = SiteName.KeyOf(url) is { } site && icons.TryGetValue(site, out var icon) ? icon : null;
        if (finder is null || known?.Width >= goodSize) return known?.Image;
        try
        {
            var found = await Task.Run(async () => await finder.FindAsync(url, file => SiteIcon.Decode(file)?.Width ?? 0) is { } file ? SiteIcon.Decode(file) : null);
            return found is not null && found.Width > (known?.Width ?? 0) ? found.Image : known?.Image;
        }
        catch (HttpRequestException)
        {
            return known?.Image;
        }
    }

    /// <summary>Waits until everything is written.</summary>
    public Task FlushAsync() => disk;

    private void Add(string site, SiteIcon icon)
    {
        // Pages offer their logo in several sizes. One of the same size may be newer.
        if (icons.TryGetValue(site, out var old) && (old.Width > icon.Width || old.File.AsSpan().SequenceEqual(icon.File))) return;
        icons[site] = icon;
        saved.Remove(site);
        SaveWanted();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private async void FindMissing(IReadOnlyList<Shortcut> shortcuts)
    {
        if (finder is null) return;
        await Task.WhenAll(shortcuts.Select(FindAsync));

        async Task FindAsync(Shortcut shortcut)
        {
            if (SiteName.KeyOf(shortcut.Url) is not { } site || icons.ContainsKey(site) || !asked.Add(site)) return;
            try
            {
                var icon = await Task.Run(async () =>
                    await finder.FindAsync(shortcut.Url, file => SiteIcon.Decode(file)?.Width ?? 0) is { } file ? SiteIcon.Decode(file) : null);
                if (icon is not null) Add(site, icon);
            }
            catch (HttpRequestException)
            {
                // Probably offline, so the next change of the shortcuts may try again
                asked.Remove(site);
            }
        }
    }

    private void SaveWanted()
    {
        if (folder is null || settings is null || library is null) return;
        var wanted = settings.Current.Shortcuts.Select(shortcut => shortcut.Url).Concat(library.Bookmarks.Bookmarks.Keys)
            .Select(SiteName.KeyOf).OfType<string>().ToHashSet();
        foreach (var site in saved.Where(site => !wanted.Contains(site)).ToList())
        {
            saved.Remove(site);
            Write(() => File.Delete(PathOf(folder, site)));
        }
        foreach (var (site, icon) in icons)
        {
            if (!wanted.Contains(site) || !saved.Add(site)) continue;
            Write(() =>
            {
                Directory.CreateDirectory(folder);
                File.WriteAllBytes(PathOf(folder, site), icon.File);
            });
        }
    }

    private void Write(Action change) => disk = disk.ContinueWith(_ =>
    {
        try
        {
            change();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Without space on the disk, the logo is only missing after the next start
        }
    }, TaskScheduler.Default);

    private static string PathOf(string folder, string site) => Path.Combine(folder, $"{FilePrefix}{site}.png");

    private static List<(string Site, SiteIcon Icon)> Read(string folder)
    {
        var found = new List<(string, SiteIcon)>();
        try
        {
            if (!Directory.Exists(folder)) return found;
            foreach (var path in Directory.EnumerateFiles(folder, FilePrefix + "*.png"))
            {
                if (SiteIcon.Decode(File.ReadAllBytes(path)) is { } icon) found.Add((Path.GetFileNameWithoutExtension(path)[FilePrefix.Length..], icon));
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Logos are only decoration
        }
        return found;
    }

    /// <param name="File">A small PNG file.</param>
    private sealed record SiteIcon(byte[] File, BitmapSource Image, int Width)
    {
        // Windows can have more decoders installed, which files from the internet shouldn't reach
        private static readonly byte[][] KnownStarts = [[0x89, 0x50, 0x4E, 0x47], [0, 0, 1, 0], [0xFF, 0xD8, 0xFF], "GIF8"u8.ToArray()];

        /// <summary>Null when the file isn't a usable image. Works on any thread.</summary>
        /// <remarks>Some sites have a white logo for dark tabs. Here, logos lie on white, where nobody would see it.</remarks>
        public static SiteIcon? Decode(byte[] file)
        {
            if (!KnownStarts.Any(start => file.AsSpan().StartsWith(start))) return null;
            try
            {
                var decoder = BitmapDecoder.Create(new MemoryStream(file), BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.OnDemand);
                // An icon file holds several sizes
                BitmapSource image = decoder.Frames.MaxBy(frame => frame.PixelWidth)!;
                var largest = Math.Max(image.PixelWidth, image.PixelHeight);
                if (Math.Min(image.PixelWidth, image.PixelHeight) < 8 || largest > MaxSourceSize) return null;
                if (largest > MaxSize) image = new TransformedBitmap(image, new ScaleTransform((double)MaxSize / largest, (double)MaxSize / largest));
                if (IsWhite(image)) return null;
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(image));
                using var small = new MemoryStream();
                encoder.Save(small);
                var shown = new BitmapImage();
                shown.BeginInit();
                shown.CacheOption = BitmapCacheOption.OnLoad;
                shown.StreamSource = new MemoryStream(small.ToArray());
                shown.EndInit();
                shown.Freeze();
                return new SiteIcon(small.ToArray(), shown, shown.PixelWidth);
            }
            catch (Exception e) when (e is NotSupportedException or IOException or FormatException or ArgumentException or InvalidOperationException or OverflowException or System.Runtime.InteropServices.COMException)
            {
                return null;
            }
        }

        private static bool IsWhite(BitmapSource image)
        {
            var plain = new FormatConvertedBitmap(image, PixelFormats.Bgra32, null, 0);
            var pixels = new byte[plain.PixelWidth * plain.PixelHeight * 4];
            plain.CopyPixels(pixels, plain.PixelWidth * 4, 0);
            var (seen, white) = (0, 0);
            for (var i = 0; i < pixels.Length; i += 4)
            {
                if (pixels[i + 3] < 128) continue;
                seen++;
                if (Math.Min(pixels[i], Math.Min(pixels[i + 1], pixels[i + 2])) > 225) white++;
            }
            return white >= seen * 0.95;
        }
    }
}
