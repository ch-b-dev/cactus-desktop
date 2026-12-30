namespace Cactus.Core.Library;

/// <summary>One row per address. Visiting it again moves it to the top.</summary>
/// <param name="LastVisited">In milliseconds since 1970, as on Android.</param>
public sealed record HistoryEntry(string Url, string Title, long LastVisited, int Visits)
{
    public string Name => string.IsNullOrWhiteSpace(Title) ? AddressInput.ToDisplay(Url) : Title;
}
