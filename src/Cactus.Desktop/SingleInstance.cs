using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace Cactus.Desktop;

/// <summary>
/// Two Cactus processes would overwrite each other's tabs, so a second one only tells the first what the user wants.
/// </summary>
public sealed class SingleInstance : IDisposable
{
    private const int AnyProcess = -1;
    private const int MaxLength = 32_768;
    private static readonly TimeSpan MaxWait = TimeSpan.FromSeconds(5);

    private readonly string name;
    private readonly EventWaitHandle handle;
    private readonly CancellationTokenSource stop = new();

    /// <param name="folder">Each data folder is its own browser.</param>
    public SingleInstance(string folder)
    {
        name = "Cactus-" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(folder.ToUpperInvariant())), 0, 16);
        handle = new EventWaitHandle(false, EventResetMode.AutoReset, $@"Local\{name}", out var isFirst);
        IsFirst = isFirst;
    }

    public bool IsFirst { get; }

    /// <summary>Tells the first process what the user wants, or an empty text for a new window. False if it doesn't answer.</summary>
    public async Task<bool> AskFirstAsync(string? link)
    {
        // Windows only lets the active program bring a window of another one to the front
        AllowSetForegroundWindow(AnyProcess);
        try
        {
            // The first process can still be starting
            await using var pipe = new NamedPipeClientStream(".", name, PipeDirection.Out, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
            using var limit = new CancellationTokenSource(MaxWait);
            await pipe.ConnectAsync(limit.Token);
            await pipe.WriteAsync(Encoding.UTF8.GetBytes(link ?? ""), limit.Token);
            return true;
        }
        catch (Exception e) when (e is IOException or OperationCanceledException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <param name="action">Runs on the calling thread with the link, or with an empty text for a new window.</param>
    public async Task ListenAsync(Action<string> action)
    {
        while (!stop.IsCancellationRequested)
        {
            try
            {
                // Only programs of the same Windows user get in
                await using var pipe = new NamedPipeServerStream(
                    name, PipeDirection.In, NamedPipeServerStream.MaxAllowedServerInstances, PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await pipe.WaitForConnectionAsync(stop.Token);
                using var limit = CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
                limit.CancelAfter(MaxWait);
                if (await ReadAsync(pipe, limit.Token) is { } text) action(text);
            }
            catch (OperationCanceledException)
            {
                // Cactus closes, or the other side said nothing
            }
            catch (IOException)
            {
                // The other process is gone. Not too fast, in case it is a lasting problem.
                await Task.Delay(100);
            }
        }
    }

    public void Dispose()
    {
        stop.Cancel();
        handle.Dispose();
    }

    private static async Task<string?> ReadAsync(Stream stream, CancellationToken cancellation)
    {
        var buffer = new byte[MaxLength];
        var length = 0;
        int count;
        while ((count = await stream.ReadAsync(buffer.AsMemory(length), cancellation)) > 0)
        {
            length += count;
            if (length == MaxLength) return null;
        }
        return Encoding.UTF8.GetString(buffer, 0, length);
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AllowSetForegroundWindow(int process);
}
