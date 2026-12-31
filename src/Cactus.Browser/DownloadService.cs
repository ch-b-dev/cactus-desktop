using System.Collections.Immutable;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Windows.Threading;
using Cactus.Core.Library;
using Microsoft.Web.WebView2.Core;

namespace Cactus.Browser;

/// <summary>
/// The list of downloads, shared by all windows. Everything runs on the interface thread. The engine only reports
/// about a download while the page that started it is alive, so each one belongs to its page.
/// </summary>
public sealed class DownloadService
{
    private sealed class Source(object page, CoreWebView2DownloadOperation operation)
    {
        public object Page => page;
        public CoreWebView2DownloadOperation Operation { get; set; } = operation;

        /// <summary>Where the engine put the file. After a break, it can say another name than the one it uses.</summary>
        public HashSet<string> Paths { get; } = [operation.ResultFilePath];

        /// <summary>How often the file was complete, while the engine still didn't call it done.</summary>
        public int Waits { get; set; }

        public bool HadFile { get; set; }

        /// <summary>How often it was continued since it got further than ever before.</summary>
        public int Tries { get; set; }

        public long NextTry { get; set; }
        public long ReceivedBefore { get; set; }
    }

    // With the pauses between them, about ten minutes in which the network is there but the server isn't
    private const int MaxTries = 25;
    private const int MaxPause = 30;

    // Checking a normal file takes less than this many seconds
    private const int PatienceForCheck = 3;

    private readonly LibraryService library;
    private readonly Dictionary<long, Source> sources = [];
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(1) };

    private readonly Func<bool> hasNetwork;

    /// <param name="hasNetwork">Only tests have their own answer.</param>
    public DownloadService(LibraryService library, Func<bool>? hasNetwork = null)
    {
        this.library = library;
        this.hasNetwork = hasNetwork ?? NetworkInterface.GetIsNetworkAvailable;
        Items = [.. library.SavedDownloads];
        timer.Tick += (_, _) =>
        {
            ContinueBroken();
            LookForHeldFiles();
        };
    }

    /// <summary>Newest first.</summary>
    public ImmutableList<Download> Items { get; private set; }

    public event EventHandler? Changed;

    /// <summary>A download is done, or it failed.</summary>
    public event EventHandler<Download>? Ended;

    /// <summary>SmartScreen doesn't trust a file, and waits for the user to keep or delete it.</summary>
    public event EventHandler<Download>? Held;

    public void Add(object page, CoreWebView2DownloadOperation operation, bool isPrivate)
    {
        if (FindBroken(page, operation.Uri) is { } known)
        {
            sources[known].Operation = operation;
            sources[known].Paths.Add(operation.ResultFilePath);
            Follow(known, operation);
            Update(known);
            return;
        }
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        // The time is also a good number, as long as no two are the same
        var id = Math.Max(now, Items.Select(item => item.Id).DefaultIfEmpty().Max() + 1);
        var download = Read(new Download(id, operation.Uri, operation.ResultFilePath, DownloadState.Running, 0, -1, now, isPrivate), operation);
        sources[id] = new Source(page, operation);
        Items = Items.Insert(0, download);
        library.SaveDownload(download);
        timer.Start();
        Follow(id, operation);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private void Follow(long id, CoreWebView2DownloadOperation operation)
    {
        operation.BytesReceivedChanged += (_, _) => UpdateFrom();
        operation.StateChanged += (_, _) => UpdateFrom();

        void UpdateFrom()
        {
            if (sources.TryGetValue(id, out var source) && source.Operation == operation) Update(id);
        }
    }

    /// <summary>
    /// After a short break, the engine goes on by itself. It reports that as a new download, and says nothing more about the
    /// old one, which would look as if it ran forever. Such an old one has a reason for its break, but claims to run.
    /// </summary>
    private long? FindBroken(object page, string url)
    {
        foreach (var (id, source) in sources)
        {
            if (source.Page == page && Find(id) is { IsActive: true } item && item.Url == url
                && Ask(id, old => old.State == CoreWebView2DownloadState.InProgress && IsConnectionProblem(old.InterruptReason))) return id;
        }
        return null;
    }

    /// <summary>These downloads would stop if the page, or any page if it is null, was closed.</summary>
    public bool HasActive(object? page = null) =>
        Items.Any(item => item.IsActive && sources.TryGetValue(item.Id, out var source) && (page is null || source.Page == page));

    public bool CanResume(long id) => Ask(id, operation => operation.CanResume);

    public void Pause(long id) => Tell(id, operation => operation.Pause());

    public void Resume(long id) => Tell(id, operation => operation.Resume());

    /// <summary>Stops the download. The engine deletes the part that is there already.</summary>
    public void Cancel(long id)
    {
        Tell(id, operation => operation.Cancel());
        if (Find(id) is { IsWaiting: true } broken && sources.TryGetValue(id, out var source)) DeletePart(broken, source.Paths);
        // A failed download that could go on doesn't report this
        if (Find(id) is { State: DownloadState.Running or DownloadState.Paused } item) Replace(item with { State = DownloadState.Cancelled, IsHeld = false, IsWaiting = false });
        sources.Remove(id);
    }

    /// <summary>After a break, the engine leaves its part of the file, with the name of a complete one.</summary>
    private static void DeletePart(Download download, IEnumerable<string> paths)
    {
        if (download.Total >= 0 && download.Received >= download.Total) return;
        foreach (var path in paths)
        {
            try
            {
                // With another size, it is something else
                if (new FileInfo(path) is { Exists: true } file && file.Length == download.Received) file.Delete();
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // Somebody has it open. It only takes up room.
            }
        }
    }

    /// <summary>Takes an ended download off the list. The file stays.</summary>
    public void Remove(long id)
    {
        if (Find(id) is not { IsActive: false } item) return;
        sources.Remove(id);
        Items = Items.Remove(item);
        library.DeleteDownload(id);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void RemoveEnded(bool isPrivate)
    {
        foreach (var item in Items.Where(item => !item.IsActive && item.IsPrivate == isPrivate)) Remove(item.Id);
    }

    /// <summary>The page closes now, and its downloads with it.</summary>
    public void Release(object page)
    {
        foreach (var id in sources.Where(source => source.Value.Page == page).Select(source => source.Key).ToList())
        {
            if (Find(id) is { IsActive: true }) Cancel(id);
            sources.Remove(id);
        }
    }

    /// <summary>The last private window closed.</summary>
    public void ForgetPrivate()
    {
        foreach (var item in Items.Where(item => item.IsPrivate && item.IsActive)) Cancel(item.Id);
        RemoveEnded(isPrivate: true);
    }

    /// <summary>
    /// The engine gives up soon after the connection breaks. It can go on where it stopped, or from the start if the server
    /// can't do that, but only when it is told to.
    /// </summary>
    private void ContinueBroken()
    {
        foreach (var (id, source) in sources.ToList())
        {
            // Without any network, a try could only fail
            if (Find(id) is not { IsWaiting: true } || Environment.TickCount64 < source.NextTry || !hasNetwork()
                || !Ask(id, operation => operation.State == CoreWebView2DownloadState.Interrupted)) continue;
            source.Tries++;
            source.NextTry = Environment.TickCount64 + 1000 * Math.Min(MaxPause, 1 << Math.Min(source.Tries, 10));
            Tell(id, operation => operation.Resume());
        }
    }

    private static bool IsConnectionProblem(CoreWebView2DownloadInterruptReason reason) => reason is
        CoreWebView2DownloadInterruptReason.NetworkFailed or CoreWebView2DownloadInterruptReason.NetworkTimeout or
        CoreWebView2DownloadInterruptReason.NetworkDisconnected or CoreWebView2DownloadInterruptReason.NetworkServerDown or
        CoreWebView2DownloadInterruptReason.ServerContentLengthMismatch;

    /// <summary>
    /// The engine says nothing when its safety check stops a file. It shows its own warning, or deletes the file if it
    /// is known to be harmful.
    /// </summary>
    private void LookForHeldFiles()
    {
        foreach (var (id, source) in sources.ToList())
        {
            if (Find(id) is not { State: DownloadState.Running, IsWaiting: false } item || item.Total <= 0 || item.Received < item.Total)
            {
                source.Waits = 0;
                continue;
            }
            source.Waits++;
            if (File.Exists(item.Path))
            {
                source.HadFile = true;
            }
            else if (source.HadFile)
            {
                sources.Remove(id);
                Replace(item with { State = DownloadState.Blocked, IsHeld = false });
                continue;
            }
            if (source.Waits < PatienceForCheck || item.IsHeld) continue;
            Replace(item with { IsHeld = true });
            Held?.Invoke(this, item);
        }
        if (!HasActive()) timer.Stop();
    }

    private Download? Find(long id) => Items.Find(item => item.Id == id);

    private void Update(long id)
    {
        if (!sources.TryGetValue(id, out var source) || Find(id) is not { } before) return;
        var after = Read(before, source.Operation);
        if (after.Received > source.ReceivedBefore) source.Tries = 0;
        source.ReceivedBefore = Math.Max(source.ReceivedBefore, after.Received);
        if (after.State == DownloadState.Failed && source.Tries < MaxTries && source.Operation.CanResume && IsConnectionProblem(source.Operation.InterruptReason))
        {
            after = after with { State = DownloadState.Running, IsWaiting = true };
            timer.Start();
        }
        // It can take seconds until a try fails, so the wait is only over when something comes
        else if (before.IsWaiting && after.State == DownloadState.Running && after.Received == before.Received) after = after with { IsWaiting = true };
        if (after.State is DownloadState.Done or DownloadState.Cancelled or DownloadState.Blocked) sources.Remove(id);
        Replace(after.State == DownloadState.Running ? after : after with { IsHeld = false });
    }

    private void Replace(Download after)
    {
        if (Find(after.Id) is not { } before || before == after) return;
        Items = Items.Replace(before, after);
        // The progress alone isn't worth writing to the disk
        if (before.State != after.State) library.SaveDownload(after);
        Changed?.Invoke(this, EventArgs.Empty);
        if (before.State != after.State && !after.IsActive) Ended?.Invoke(this, after);
    }

    private static Download Read(Download download, CoreWebView2DownloadOperation operation) => download with
    {
        Path = operation.ResultFilePath,
        IsWaiting = false,
        Received = operation.BytesReceived,
        Total = operation.TotalBytesToReceive is { } total and > 0 ? (long)total : -1,
        State = operation.State switch
        {
            CoreWebView2DownloadState.Completed => DownloadState.Done,
            CoreWebView2DownloadState.InProgress => DownloadState.Running,
            _ => operation.InterruptReason switch
            {
                CoreWebView2DownloadInterruptReason.UserPaused => DownloadState.Paused,
                CoreWebView2DownloadInterruptReason.UserCanceled => DownloadState.Cancelled,
                CoreWebView2DownloadInterruptReason.FileMalicious or CoreWebView2DownloadInterruptReason.FileBlockedByPolicy or
                    CoreWebView2DownloadInterruptReason.FileSecurityCheckFailed => DownloadState.Blocked,
                _ => DownloadState.Failed
            }
        }
    };

    private bool Ask(long id, Func<CoreWebView2DownloadOperation, bool> question)
    {
        try
        {
            return sources.TryGetValue(id, out var source) && question(source.Operation);
        }
        catch (Exception e) when (e is COMException or InvalidOperationException)
        {
            // The engine stopped, and all downloads with it
            return false;
        }
    }

    private void Tell(long id, Action<CoreWebView2DownloadOperation> order) => Ask(id, operation =>
    {
        order(operation);
        return true;
    });
}
