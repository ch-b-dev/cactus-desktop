using System.Security.Cryptography;

namespace Cactus.Core.Updates;

public enum UpdateStatus
{
    Idle,
    Checking,
    UpToDate,
    Available,
    Downloading,
    /// <summary>GitHub couldn't be reached.</summary>
    CheckFailed,
    /// <summary>The update couldn't be downloaded, or it isn't what the maker of Cactus published.</summary>
    InstallFailed
}

public sealed record UpdateState(UpdateStatus Status, Release? Release = null, int Percent = 0);

/// <param name="Folder">For the installer, until it has run.</param>
/// <param name="PublicKey">The key that belongs to the signatures of the installers.</param>
/// <param name="IsSupported">False if Cactus wasn't installed, because an installer can't update it then.</param>
public sealed record UpdateSource(Uri Feed, string PublicKey, string Folder, Version Installed, bool IsSupported);

/// <summary>
/// Finds new versions on GitHub. Nothing is installed before the user asks for it. All methods belong to the thread
/// of the interface, and the event comes there.
/// </summary>
/// <param name="versionOf">Reads the version that an installer contains.</param>
/// <param name="install">Starts the installer. False if the user changed their mind.</param>
public sealed class UpdateService(UpdateSource source, HttpClient client, Func<string, string?> versionOf, Func<string, bool> install)
{
    private const long MaxInstaller = 300L * 1024 * 1024;
    private const int MaxSignature = 1024;
    private static readonly TimeSpan FirstCheck = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan CheckInterval = TimeSpan.FromDays(1);
    private static readonly TimeSpan MaxSilence = TimeSpan.FromSeconds(30);

    public bool IsSupported => source.IsSupported;

    public UpdateState State { get; private set; } = new(UpdateStatus.Idle);

    public event EventHandler? Changed;

    /// <summary>Looks once a day, as long as the user wants it.</summary>
    public async Task KeepUpToDateAsync(Func<bool> isWanted, CancellationToken cancellation = default)
    {
        if (!IsSupported) return;
        try
        {
            // The start of the browser goes first, and an installer that just ran has ended by then
            await Task.Delay(FirstCheck, cancellation);
            // The user can be faster and have started an update already
            if (State.Status != UpdateStatus.Downloading) DeleteInstallers();
            while (true)
            {
                if (isWanted()) await CheckAsync(quietly: true);
                await Task.Delay(CheckInterval, cancellation);
            }
        }
        catch (OperationCanceledException)
        {
            // Cactus closes
        }
    }

    /// <param name="quietly">Without a message when it fails, because the user didn't ask.</param>
    public async Task CheckAsync(bool quietly = false)
    {
        if (!IsSupported || State.Status is UpdateStatus.Checking or UpdateStatus.Downloading) return;
        var before = State;
        if (!quietly) Set(new UpdateState(UpdateStatus.Checking));
        try
        {
            var release = Release.Parse(await client.GetStringAsync(source.Feed));
            if (quietly && State != before) return;
            if (release is null) Set(quietly ? before : new UpdateState(UpdateStatus.CheckFailed));
            else Set(release.Version > source.Installed ? new UpdateState(UpdateStatus.Available, release) : new UpdateState(UpdateStatus.UpToDate));
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException)
        {
            if (!quietly) Set(new UpdateState(UpdateStatus.CheckFailed));
        }
    }

    /// <summary>Downloads the release that was found, checks it and starts its installer.</summary>
    public async Task InstallAsync()
    {
        if (State is not { Release: { } release, Status: UpdateStatus.Available or UpdateStatus.InstallFailed }) return;
        Set(new UpdateState(UpdateStatus.Downloading, release));
        try
        {
            DeleteInstallers();
            Directory.CreateDirectory(source.Folder);
            var path = Path.Combine(source.Folder, $"Cactus-Desktop-{release.Version}-setup.exe");
            using var signature = new MemoryStream();
            await DownloadAsync(release.Signature, signature, MaxSignature, null);
            await using (var file = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None, 65536, useAsync: true))
                await DownloadAsync(release.Installer, file, MaxInstaller, percent => Set(new UpdateState(UpdateStatus.Downloading, release, percent)));
            // The version too, or an old installer with a real signature could bring back old mistakes
            var isGenuine = await Task.Run(() => IsSigned(path, signature.ToArray()) && Release.ParseVersion(versionOf(path)) == release.Version);
            if (!isGenuine) DeleteInstallers();
            else if (install(path)) return;
            Set(new UpdateState(isGenuine ? UpdateStatus.Available : UpdateStatus.InstallFailed, release));
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException or IOException or UnauthorizedAccessException
                                      or CryptographicException or System.ComponentModel.Win32Exception)
        {
            Set(new UpdateState(UpdateStatus.InstallFailed, release));
        }
    }

    private bool IsSigned(string path, byte[] signature)
    {
        using var key = ECDsa.Create();
        key.ImportSubjectPublicKeyInfo(Convert.FromBase64String(source.PublicKey), out _);
        using var file = File.OpenRead(path);
        return key.VerifyData(file, signature, HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence);
    }

    private async Task DownloadAsync(Uri address, Stream target, long max, Action<int>? progress)
    {
        using var limit = new CancellationTokenSource(MaxSilence);
        using var response = await client.GetAsync(address, HttpCompletionOption.ResponseHeadersRead, limit.Token);
        response.EnsureSuccessStatusCode();
        var size = response.Content.Headers.ContentLength;
        await using var body = await response.Content.ReadAsStreamAsync(limit.Token);
        var buffer = new byte[128 * 1024];
        long done = 0;
        var shown = 0;
        while (true)
        {
            limit.CancelAfter(MaxSilence);
            var read = await body.ReadAsync(buffer, limit.Token);
            if (read == 0) return;
            done += read;
            if (done > max) throw new IOException("The file is too big.");
            await target.WriteAsync(buffer.AsMemory(0, read), limit.Token);
            var percent = size > 0 ? (int)(done * 100 / size.Value) : 0;
            if (percent == shown) continue;
            shown = percent;
            progress?.Invoke(percent);
        }
    }

    private void DeleteInstallers()
    {
        try
        {
            if (Directory.Exists(source.Folder)) Directory.Delete(source.Folder, recursive: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // It only takes some space until the next time
        }
    }

    private void Set(UpdateState state)
    {
        if (state == State) return;
        State = state;
        Changed?.Invoke(this, EventArgs.Empty);
    }
}
