namespace Cactus.Core.Library;

public static class FileSize
{
    private static readonly string[] Units = ["KB", "MB", "GB", "TB"];

    /// <summary>For example "3.4 MB", counted in steps of 1024 as Windows does.</summary>
    public static string ToText(long bytes)
    {
        if (bytes < 1024) return $"{bytes} bytes";
        var size = bytes / 1024.0;
        var unit = 0;
        while (size >= 999.5 && unit < Units.Length - 1)
        {
            size /= 1024;
            unit++;
        }
        return size < 9.95 ? $"{size:0.#} {Units[unit]}" : $"{size:0} {Units[unit]}";
    }
}
