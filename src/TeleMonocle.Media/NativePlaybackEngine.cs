using LibVLCSharp.Shared;
using TeleMonocle.Core;

namespace TeleMonocle.Media;

public sealed class NativePlaybackEngine : IAsyncDisposable
{
    private readonly LibVLC _engine;
    private bool _disposed;

    public NativePlaybackEngine(string? subtitleFont = null, SubtitleSize subtitleSize = SubtitleSize.Default, bool boldSubtitles = false,
        bool preferBundledPluginCache = false)
    {
        StartupDiagnostics.Write("Native engine initialization started");
        LibVLCSharp.Shared.Core.Initialize();
        StartupDiagnostics.Write("Native libraries loaded");
        var options = new List<string> { "--no-video-title-show", "--no-osd", "--file-caching=300" };
        // LibVLC 3.0.24 MMDevice leaks its init semaphore on each audio-output close.
        if (OperatingSystem.IsWindows()) options.Add("--aout=directsound");
        if (!string.IsNullOrWhiteSpace(subtitleFont)) options.Add($"--freetype-font={subtitleFont.Trim()}");
        if (boldSubtitles) options.Add("--freetype-bold");
        var relativeSize = subtitleSize switch
        {
            SubtitleSize.Small => "--freetype-rel-fontsize=18",
            SubtitleSize.Large => "--freetype-rel-fontsize=12",
            SubtitleSize.ExtraLarge => "--freetype-rel-fontsize=6",
            _ => null
        };
        if (relativeSize is not null) options.Add(relativeSize);
        _engine = CreateEngine(options, preferBundledPluginCache);
        if (StartupDiagnostics.Enabled)
            _engine.Log += (_, e) => StartupDiagnostics.Write($"VLC {e.Level} {e.Module}: {e.Message}");
        StartupDiagnostics.Write("Native engine initialization completed");
    }

    private static LibVLC CreateEngine(List<string> options, bool preferBundledPluginCache)
    {
        if (preferBundledPluginCache && string.IsNullOrEmpty(Environment.GetEnvironmentVariable("VLC_PLUGIN_PATH")))
        {
            try
            {
                // ZIP extraction can shift DLL timestamps. The portable package ships the cache and DLLs together.
                var cached = new LibVLC(StartupDiagnostics.Enabled, [.. options, "--no-plugins-scan"]);
                if (cached.AudioOutputs.Any(output => output.Name == "directsound"))
                {
                    StartupDiagnostics.Write("Using bundled VLC plugin cache");
                    return cached;
                }
                cached.Dispose();
            }
            catch (VLCException exception)
            {
                StartupDiagnostics.Write("Could not initialize VLC from the bundled plugin cache: " + exception.Message);
            }
            StartupDiagnostics.Write("Bundled VLC plugin cache unavailable, scanning plugins");
        }
        return new LibVLC(StartupDiagnostics.Enabled, options.ToArray());
    }

    public static void GeneratePluginCache()
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("Plugin cache generation currently supports Windows.");
        LibVLCSharp.Shared.Core.Initialize();
        using var engine = new LibVLC("--reset-plugins-cache");
    }

    public NativePlayback CreateSession()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return new NativePlayback(_engine);
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed) return;
        _disposed = true;
        await Task.Run(_engine.Dispose);
    }
}
