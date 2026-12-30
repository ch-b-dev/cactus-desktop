using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Cactus.AdBlock;

/// <summary>
/// The filter lists on disk: copies that come with the app, newer ones from the internet, and the lists that the
/// user added. A list is only replaced by a complete new one, so a failed update changes nothing.
/// </summary>
/// <param name="folder">Where downloaded lists are kept.</param>
public sealed class FilterStore(string folder, HttpClient client)
{
    private const string VersionMark = "! Version: ";
    private const int MinRules = 10_000;
    private const long MaxBytes = 30_000_000;

    private static readonly string[] Names = ["easylist.txt", "easyprivacy.txt"];
    private static readonly TimeSpan MaxTime = TimeSpan.FromSeconds(90);

    /// <param name="Date">When the older of the two main lists was made.</param>
    public sealed record Loaded(FilterSet Rules, DateTimeOffset Date);

    /// <summary>Works without the internet. A list that can't be read is left out, or its older copy is used.</summary>
    public Loaded Load(IEnumerable<string> customLists, string ownRules)
    {
        var builder = new FilterSet.Builder();
        var date = DateTimeOffset.MaxValue;
        foreach (var name in Names)
        {
            var bundled = ReadBundled(name);
            var saved = ReadSaved(name);
            // After an update of the app, the bundled copy can be the newer one
            IReadOnlyList<string> lines = saved is not null && DateOf(saved) > DateOf(bundled) ? saved : bundled;
            foreach (var line in lines) builder.Add(line);
            if (DateOf(lines) < date) date = DateOf(lines);
        }
        foreach (var address in customLists)
        {
            foreach (var line in ReadSaved(FileNameOf(address)) ?? []) builder.Add(line);
        }
        foreach (var line in ownRules.Split('\n')) builder.Add(line);
        return new Loaded(builder.Build(), date);
    }

    /// <summary>Downloads the main lists and the given ones.</summary>
    /// <returns>The addresses that failed. Their old copies stay in use.</returns>
    public async Task<IReadOnlyList<string>> UpdateAsync(IEnumerable<string> customLists, CancellationToken cancellation = default)
    {
        var addresses = Names.Select(name => "https://easylist.to/easylist/" + name).Concat(customLists).ToList();
        var results = await Task.WhenAll(addresses.Select((address, i) =>
            DownloadAsync(address, i < Names.Length ? Names[i] : null, cancellation))).ConfigureAwait(false);
        return [.. addresses.Where((_, i) => !results[i])];
    }

    /// <summary>False if the address gives no usable filter list.</summary>
    public Task<bool> AddAsync(string address, CancellationToken cancellation = default) => DownloadAsync(address, null, cancellation);

    public void Remove(string address)
    {
        try
        {
            File.Delete(Path.Combine(folder, FileNameOf(address)));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // The file isn't used any more, it only takes some space
        }
    }

    internal static DateTimeOffset DateOf(IEnumerable<string> lines)
    {
        var version = lines.Take(20).FirstOrDefault(line => line.StartsWith(VersionMark, StringComparison.Ordinal))?[VersionMark.Length..].Trim();
        return DateTimeOffset.TryParseExact(version, "yyyyMMddHHmm", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var date)
            ? date
            : DateTimeOffset.MinValue;
    }

    /// <param name="mainList">The file name of a main list, or null for a list of the user.</param>
    private async Task<bool> DownloadAsync(string address, string? mainList, CancellationToken cancellation)
    {
        // Rules decide what pages may load, so nobody on the way may change them
        if (!Uri.TryCreate(address, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps) return false;
        var target = Path.Combine(folder, mainList ?? FileNameOf(address));
        var temporary = $"{target}.{Guid.NewGuid():N}.new";
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        limit.CancelAfter(MaxTime);
        try
        {
            Directory.CreateDirectory(folder);
            using var response = await client.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, limit.Token).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            // A redirect can lead to an address without encryption
            if (response.RequestMessage?.RequestUri?.Scheme != Uri.UriSchemeHttps) return false;
            if (!await SaveAsync(response, temporary, mainList is not null, limit.Token).ConfigureAwait(false)) return false;
            File.Move(temporary, target, overwrite: true);
            return true;
        }
        catch (Exception e) when (e is HttpRequestException or IOException or UnauthorizedAccessException or OperationCanceledException)
        {
            return false;
        }
        finally
        {
            try
            {
                File.Delete(temporary);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // Its name is never used again
            }
        }
    }

    /// <summary>Keeps only the lines that are used. False if this isn't a complete filter list.</summary>
    private static async Task<bool> SaveAsync(HttpResponseMessage response, string path, bool isMainList, CancellationToken cancellation)
    {
        var rules = 0;
        var isDated = false;
        long size = 0;
        await using var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 65536, useAsync: true);
        await using var writer = new StreamWriter(file, new UTF8Encoding(false), leaveOpen: true) { NewLine = "\n" };
        using var reader = new StreamReader(await response.Content.ReadAsStreamAsync(cancellation).ConfigureAwait(false));
        while (await reader.ReadLineAsync(cancellation).ConfigureAwait(false) is { } line)
        {
            size += line.Length + 1;
            if (size > MaxBytes) return false;
            // A sign-in page of a Wi-Fi network, for example, must not replace a list
            if (rules == 0 && line.TrimStart().StartsWith('<')) return false;
            var isDate = line.StartsWith(VersionMark, StringComparison.Ordinal);
            var isRule = FilterSet.IsUsed(line);
            isDated |= isDate;
            if (isRule) rules++;
            if (isDate || isRule) await writer.WriteLineAsync(line.AsMemory(), cancellation).ConfigureAwait(false);
        }
        await writer.FlushAsync(cancellation).ConfigureAwait(false);
        // To the disk itself, or a power cut after the swap could leave an empty file
        file.Flush(flushToDisk: true);
        return isMainList ? isDated && rules >= MinRules : rules > 0;
    }

    private static List<string> ReadBundled(string name)
    {
        using var reader = new StreamReader(typeof(FilterStore).Assembly.GetManifestResourceStream(name)
            ?? throw new InvalidOperationException($"{name} is missing in the app"));
        var lines = new List<string>(60_000);
        while (reader.ReadLine() is { } line) lines.Add(line);
        return lines;
    }

    private string[]? ReadSaved(string name)
    {
        try
        {
            return File.ReadAllLines(Path.Combine(folder, name));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static string FileNameOf(string address) =>
        $"custom-{Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(address)))[..24]}.txt";
}
