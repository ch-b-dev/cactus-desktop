namespace Cactus.AdBlock;

/// <param name="AllowedSites">Sites where nothing is blocked.</param>
/// <param name="CustomLists">Addresses of lists that the user added.</param>
public sealed record BlockSettings(
    bool IsEnabled, IReadOnlyList<string> AllowedSites, IReadOnlyList<string> CustomLists, string OwnRules);

/// <summary>Checks requests against the filter lists and keeps the lists up to date.</summary>
public sealed class AdBlocker(FilterStore store) : IDisposable
{
    private static readonly TimeSpan MaxAge = TimeSpan.FromDays(7);
    private static readonly TimeSpan FirstCheck = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan CheckInterval = TimeSpan.FromHours(6);

    private readonly CancellationTokenSource ending = new();
    private readonly SemaphoreSlim oneAtATime = new(1);
    private readonly Dictionary<string, bool> privateChoices = [];
    private volatile BlockSettings settings = new(false, [], [], "");
    private volatile FilterSet? rules;

    /// <summary>The settings that the rules were loaded for, or null when no rules are needed.</summary>
    private BlockSettings? loadedFor;

    /// <summary>Done when the rules are ready to use. Pages wait for it, or the first ones would show all ads.</summary>
    public Task Ready { get; private set; } = Task.CompletedTask;

    public bool IsEnabled => settings.IsEnabled;

    /// <summary>When the lists in use were made, or null while there are none.</summary>
    public DateTimeOffset? ListDate { get; private set; }

    public int RuleCount => rules?.Count ?? 0;

    /// <summary>Other rules are in use. It comes from a background thread.</summary>
    public event EventHandler? RulesChanged;

    /// <summary>Must be called at the start, and then for every change, always on the same thread.</summary>
    public void Apply(BlockSettings changed)
    {
        settings = changed;
        if (!changed.IsEnabled)
        {
            loadedFor = null;
            rules = null;
            return;
        }
        if (loadedFor is { } before && before.OwnRules == changed.OwnRules && before.CustomLists.SequenceEqual(changed.CustomLists)) return;
        loadedFor = changed;
        Ready = LoadAsync();
    }

    /// <param name="kind">What the page wants to load. For the page itself this must not be asked.</param>
    public bool Blocks(string url, string pageUrl, RequestKind kind, bool isPrivate = false) =>
        rules is { } current && IsActiveOn(pageUrl, isPrivate) && current.Blocks(url, pageUrl, kind);

    public bool BlocksPopup(string url, string pageUrl, bool isPrivate = false) =>
        Blocks(url, pageUrl, RequestKind.Popup, isPrivate);

    /// <summary>The style sheet that hides ad spaces on a page, or an empty text.</summary>
    public string HidingStyle(string pageUrl, bool isPrivate = false) =>
        rules is { } current && IsActiveOn(pageUrl, isPrivate) ? current.HidingStyle(pageUrl) : "";

    public bool IsActiveOn(string pageUrl, bool isPrivate = false)
    {
        var current = settings;
        if (!current.IsEnabled) return false;
        var host = SiteOf(pageUrl);
        if (isPrivate && privateChoices.TryGetValue(host, out var isActive)) return isActive;
        return !current.AllowedSites.Any(site => Covers(site, host));
    }

    /// <summary>A choice for a site in private windows. It is never saved, or it would tell which sites were visited.</summary>
    public void ChooseInPrivate(string pageUrl, bool isActive) => privateChoices[SiteOf(pageUrl)] = isActive;

    /// <summary>The last private window closed.</summary>
    public void ForgetPrivate() => privateChoices.Clear();

    /// <summary>Downloads the lists again.</summary>
    /// <returns>The addresses that failed. Their old copies stay in use.</returns>
    public async Task<IReadOnlyList<string>> UpdateAsync()
    {
        var failed = await store.UpdateAsync(settings.CustomLists, ending.Token).ConfigureAwait(false);
        if (settings.IsEnabled) await LoadAsync().ConfigureAwait(false);
        return failed;
    }

    /// <summary>Downloads a list. The settings must name it afterwards, or it isn't used.</summary>
    public Task<bool> AddListAsync(string address) => store.AddAsync(address, ending.Token);

    public void RemoveList(string address) => store.Remove(address);

    /// <summary>Looks from time to time whether the lists are a week old, until the browser ends.</summary>
    public async Task KeepUpToDateAsync()
    {
        try
        {
            await Task.Delay(FirstCheck, ending.Token).ConfigureAwait(false);
            while (true)
            {
                if (settings.IsEnabled && DateTimeOffset.UtcNow - ListDate > MaxAge) await UpdateAsync().ConfigureAwait(false);
                await Task.Delay(CheckInterval, ending.Token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
            // The browser ends
        }
    }

    public void Dispose() => ending.Cancel();

    /// <summary>The name a site is saved under when its ads are allowed.</summary>
    public static string SiteOf(string url)
    {
        var host = Hosts.Of(url);
        return host.StartsWith("www.", StringComparison.Ordinal) ? host[4..] : host;
    }

    /// <summary>The part of the host that one owner registers, such as example.co.uk.</summary>
    public static string OwnerOf(string url) => Hosts.Site(Hosts.Of(url));

    /// <summary>True if a choice for <paramref name="site"/> also counts for this host.</summary>
    public static bool Covers(string site, string host) => host == site || host.EndsWith("." + site, StringComparison.Ordinal);

    private async Task LoadAsync()
    {
        await oneAtATime.WaitAsync(ending.Token).ConfigureAwait(false);
        try
        {
            var current = settings;
            var loaded = await Task.Run(() => store.Load(current.CustomLists, current.OwnRules), ending.Token).ConfigureAwait(false);
            // It can have been switched off in the meantime
            if (!settings.IsEnabled) return;
            rules = loaded.Rules;
            ListDate = loaded.Date;
        }
        finally
        {
            oneAtATime.Release();
        }
        RulesChanged?.Invoke(this, EventArgs.Empty);
    }
}
