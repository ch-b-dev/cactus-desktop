using System.Collections.ObjectModel;
using Cactus.Browser;
using Cactus.Core;
using Cactus.Core.Library;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Cactus.Desktop.ViewModels;

public sealed partial class DownloadRow(Download download) : ObservableObject
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Name), nameof(Status), nameof(Progress), nameof(IsUnknownSize), nameof(IsActive),
        nameof(IsRunning), nameof(IsDone), nameof(CanTryAgain), nameof(IsEnded), nameof(IsHeld))]
    public partial Download Download { get; set; } = download;

    /// <summary>Paused, or failed in a way that lets it go on where it stopped.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanTryAgain))]
    public partial bool CanResume { get; set; }

    public override string ToString() => Name;
    public string Name => Download.FileName;
    public bool IsActive => Download.IsActive;
    public bool IsHeld => Download.IsHeld;
    public bool IsWaiting => Download.IsWaiting;
    public bool IsRunning => Download.State == DownloadState.Running && !IsHeld && !IsWaiting;
    public bool IsDone => Download.State == DownloadState.Done;
    public bool IsEnded => !Download.IsActive;
    public bool CanTryAgain => Download.State is DownloadState.Failed or DownloadState.Cancelled && !CanResume && AddressInput.IsWebUrl(Download.Url);
    public bool IsUnknownSize => IsActive && Download.Total < 0;
    public double Progress => Download.Total > 0 ? Math.Min(1, (double)Download.Received / Download.Total) : 0;

    public string Status
    {
        get
        {
            var received = FileSize.ToText(Download.Received);
            var progress = Download.Total > 0 ? $"{received} of {FileSize.ToText(Download.Total)}" : received;
            var site = Uri.TryCreate(Download.Url, UriKind.Absolute, out var url) && url.Host.Length > 0 ? $" · {url.Host}" : "";
            return Download.State switch
            {
                DownloadState.Running when IsHeld => "Held back: Microsoft SmartScreen doesn't know this file as safe" + site,
                DownloadState.Running when IsWaiting => $"Waiting for the connection · {progress}{site}",
                DownloadState.Running => progress + site,
                DownloadState.Paused => $"Paused · {progress}{site}",
                DownloadState.Done => received + site,
                DownloadState.Cancelled => "Cancelled" + site,
                DownloadState.Blocked => "Blocked, because the file may be dangerous" + site,
                _ => "Didn't finish" + site
            };
        }
    }
}

public sealed partial class DownloadsViewModel : ObservableObject, IDisposable
{
    private readonly DownloadService downloads;
    private readonly bool isPrivate;
    private readonly Func<string, bool> openPage;
    private readonly Action<Notice> notify;
    private readonly Action review;

    /// <param name="isPrivate">Private windows only show private downloads, and other windows only the others.</param>
    /// <param name="openPage">Opens an address, which starts the download again.</param>
    /// <param name="review">Opens the warning of the engine about files that it holds back.</param>
    public DownloadsViewModel(DownloadService downloads, bool isPrivate, Func<string, bool> openPage, Action review, Action<Notice> notify)
    {
        this.downloads = downloads;
        this.isPrivate = isPrivate;
        this.openPage = openPage;
        this.review = review;
        this.notify = notify;
        downloads.Changed += OnChanged;
        downloads.Ended += OnEnded;
        downloads.Held += OnHeld;
        Refresh();
    }

    public ObservableCollection<DownloadRow> Rows { get; } = [];

    [ObservableProperty]
    public partial bool IsEmpty { get; private set; }

    /// <summary>The button in the toolbar appears with the first download and then stays.</summary>
    [ObservableProperty]
    public partial bool IsButtonShown { get; private set; }

    [ObservableProperty]
    public partial bool IsRunning { get; private set; }

    /// <summary>Of all running downloads together, from 0 to 1.</summary>
    [ObservableProperty]
    public partial double Progress { get; private set; }

    [ObservableProperty]
    public partial bool IsUnknownSize { get; private set; }

    public void Dispose()
    {
        downloads.Changed -= OnChanged;
        downloads.Ended -= OnEnded;
        downloads.Held -= OnHeld;
    }

    [RelayCommand]
    private void Pause(DownloadRow row) => downloads.Pause(row.Download.Id);

    [RelayCommand]
    private void Resume(DownloadRow row) => downloads.Resume(row.Download.Id);

    [RelayCommand]
    private void Cancel(DownloadRow row) => downloads.Cancel(row.Download.Id);

    [RelayCommand]
    private void Remove(DownloadRow row) => downloads.Remove(row.Download.Id);

    [RelayCommand]
    private void RemoveEnded() => downloads.RemoveEnded(isPrivate);

    [RelayCommand]
    private void TryAgain(DownloadRow row)
    {
        if (openPage(row.Download.Url)) downloads.Remove(row.Download.Id);
    }

    [RelayCommand]
    private void Review() => review();

    [RelayCommand]
    private void Open(DownloadRow row)
    {
        if (row.IsDone && !FileActions.Open(row.Download)) notify(new Notice($"Windows couldn't open {row.Name}. It may have been moved or deleted."));
    }

    [RelayCommand]
    private void ShowInFolder(DownloadRow row)
    {
        if (!FileActions.ShowInFolder(row.Download)) notify(new Notice($"{row.Name} isn't there any more."));
    }

    private void OnChanged(object? sender, EventArgs e) => Refresh();

    private void OnHeld(object? sender, Download download)
    {
        if (download.IsPrivate == isPrivate)
            notify(new Notice($"Microsoft SmartScreen holds back {download.FileName}, because it may be dangerous.", "Review", review));
    }

    private void OnEnded(object? sender, Download download)
    {
        if (download.IsPrivate != isPrivate) return;
        if (download.State == DownloadState.Failed) notify(new Notice($"{download.FileName} couldn't be downloaded."));
        if (download.State == DownloadState.Blocked) notify(new Notice($"{download.FileName} was blocked, because it may be dangerous."));
    }

    private void Refresh()
    {
        var shown = downloads.Items.Where(item => item.IsPrivate == isPrivate).ToList();
        foreach (var gone in Rows.Where(row => shown.All(item => item.Id != row.Download.Id)).ToList()) Rows.Remove(gone);
        // The rows stay the same objects, so buttons keep the focus while the progress changes
        for (var i = 0; i < shown.Count; i++)
        {
            if (i == Rows.Count || Rows[i].Download.Id != shown[i].Id) Rows.Insert(i, new DownloadRow(shown[i]));
            Rows[i].Download = shown[i];
            Rows[i].CanResume = (shown[i].IsWaiting || shown[i].State is DownloadState.Paused or DownloadState.Failed) && downloads.CanResume(shown[i].Id);
        }
        var running = shown.Where(item => item.State == DownloadState.Running && !item.IsHeld && !item.IsWaiting).ToList();
        IsEmpty = Rows.Count == 0;
        IsRunning = running.Count > 0;
        IsButtonShown |= shown.Any(item => item.IsActive);
        IsUnknownSize = running.Any(item => item.Total < 0);
        Progress = running.Count == 0 || IsUnknownSize ? 0 : (double)running.Sum(item => item.Received) / running.Sum(item => item.Total);
    }
}
