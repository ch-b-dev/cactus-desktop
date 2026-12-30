using System.Text.Json;

namespace Cactus.Core.Updates;

/// <summary>A version on GitHub.</summary>
/// <param name="Signature">Proves that the installer comes from the maker of Cactus.</param>
public sealed record Release(Version Version, Uri Installer, Uri Signature)
{
    /// <summary>Null if the answer has no release that can be installed.</summary>
    public static Release? Parse(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            if (ParseVersion(root.GetProperty("tag_name").GetString()?.TrimStart('v')) is not { } version) return null;
            var name = $"Cactus-Desktop-{version}-setup.exe";
            return Find(name) is { } installer && Find(name + ".sig") is { } signature ? new Release(version, installer, signature) : null;

            Uri? Find(string file) => root.GetProperty("assets").EnumerateArray()
                .Where(asset => asset.GetProperty("name").GetString() == file)
                .Select(asset => Uri.TryCreate(asset.GetProperty("browser_download_url").GetString(), UriKind.Absolute, out var uri) ? uri : null)
                .FirstOrDefault(uri => uri?.Scheme == Uri.UriSchemeHttps);
        }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            return null;
        }
    }

    /// <summary>Always with three numbers, because 0.7.1 and 0.7.1.0 count as different.</summary>
    public static Version? ParseVersion(string? text) =>
        Version.TryParse(text?.Trim(), out var version) ? new Version(version.Major, version.Minor, Math.Max(0, version.Build)) : null;
}
