using System.Buffers.Binary;
using System.Diagnostics;
using System.IO.Pipes;
using System.Runtime.Versioning;
using System.Text;
using TeleMonocle.Core;

namespace TeleMonocle.Desktop.Platforms;

[SupportedOSPlatform("windows")]
internal static class VideoOpenRequests
{
    private const int MaxPathBytes = 128 * 1024;
    private const PipeOptions Options = PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly;

    internal static string PipeName()
    {
        using var process = Process.GetCurrentProcess();
        return $"TeleMonocle-open-video-{process.SessionId}-{ExplorerOpen.ClassIdFor(AppContext.BaseDirectory):N}";
    }

    internal static string? SingleVideoPath(string[] args)
    {
        var path = args switch
        {
            ["--open-selection", var selected] => selected,
            [var file] => file,
            _ => null
        };
        return path is not null && MediaFile.Classify(path) == MediaKind.Video && File.Exists(path) ? Path.GetFullPath(path) : null;
    }

    internal static async Task<bool> SendAsync(string name, string path)
    {
        var bytes = Encoding.UTF8.GetBytes(path);
        if (bytes.Length is 0 or > MaxPathBytes) return false;
        try
        {
            using var pipe = new NamedPipeClientStream(".", name, PipeDirection.InOut, Options);
            await pipe.ConnectAsync(150).ConfigureAwait(false);
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
            var header = new byte[sizeof(int)];
            BinaryPrimitives.WriteInt32LittleEndian(header, bytes.Length);
            await pipe.WriteAsync(header, timeout.Token).ConfigureAwait(false);
            await pipe.WriteAsync(bytes, timeout.Token).ConfigureAwait(false);
            await pipe.ReadExactlyAsync(header.AsMemory(0, 1), timeout.Token).ConfigureAwait(false);
            return header[0] == 1;
        }
        catch (Exception error) when (error is IOException or TimeoutException or OperationCanceledException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    internal static async Task ListenAsync(string name, Func<string, CancellationToken, Task<bool>> receive, CancellationToken stopping)
    {
        try
        {
            while (!stopping.IsCancellationRequested)
            {
                using var pipe = new NamedPipeServerStream(name, PipeDirection.InOut,
                    NamedPipeServerStream.MaxAllowedServerInstances, PipeTransmissionMode.Byte, Options);
                await pipe.WaitForConnectionAsync(stopping).ConfigureAwait(false);
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(stopping);
                timeout.CancelAfter(TimeSpan.FromSeconds(1));
                try
                {
                    var header = new byte[sizeof(int)];
                    await pipe.ReadExactlyAsync(header, timeout.Token).ConfigureAwait(false);
                    var length = BinaryPrimitives.ReadInt32LittleEndian(header);
                    if (length is <= 0 or > MaxPathBytes) continue;
                    var bytes = new byte[length];
                    await pipe.ReadExactlyAsync(bytes, timeout.Token).ConfigureAwait(false);
                    var accepted = await receive(Encoding.UTF8.GetString(bytes), timeout.Token).ConfigureAwait(false);
                    header[0] = accepted ? (byte)1 : (byte)0;
                    await pipe.WriteAsync(header.AsMemory(0, 1), timeout.Token).ConfigureAwait(false);
                }
                catch (Exception error) when (error is IOException or OperationCanceledException) { }
            }
        }
        catch (OperationCanceledException) when (stopping.IsCancellationRequested) { }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            StartupDiagnostics.Write("Could not listen for video opens: " + error.Message);
        }
    }
}
