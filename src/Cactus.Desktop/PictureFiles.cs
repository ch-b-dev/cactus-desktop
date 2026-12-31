using System.IO;
using System.Windows.Media.Imaging;

namespace Cactus.Desktop;

/// <summary>Saves screenshots.</summary>
public static class PictureFiles
{
    private const int MaxName = 80;

    /// <summary>Tests use another folder.</summary>
    internal static string Folder { get; set; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "Cactus");

    /// <summary>Returns the path, or null when the file can't be written.</summary>
    public static async Task<string?> SaveAsync(BitmapSource image, string title, DateTime now)
    {
        var name = NameOf(title) + now.ToString(" yyyy-MM-dd HH-mm-ss", System.Globalization.CultureInfo.InvariantCulture);
        var folder = Folder;
        try
        {
            return await Task.Run(() =>
            {
                Directory.CreateDirectory(folder);
                var path = Path.Combine(folder, name + ".png");
                for (var i = 2; File.Exists(path); i++) path = Path.Combine(folder, $"{name} ({i}).png");
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(image));
                using var file = File.Create(path);
                encoder.Save(file);
                return path;
            });
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException or OutOfMemoryException)
        {
            return null;
        }
    }

    internal static string NameOf(string title)
    {
        var allowed = string.Concat(title.Select(letter => Path.GetInvalidFileNameChars().Contains(letter) ? ' ' : letter));
        var name = string.Join(' ', allowed.Split(' ', StringSplitOptions.RemoveEmptyEntries));
        if (name.Length > MaxName)
        {
            // Never half of a letter that has two parts, such as an emoji
            name = name[..(char.IsHighSurrogate(name[MaxName - 1]) ? MaxName - 1 : MaxName)];
        }
        name = name.Trim(' ', '.');
        return name.Length == 0 ? "Screenshot" : name;
    }
}
