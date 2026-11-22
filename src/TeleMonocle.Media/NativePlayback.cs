using System.Diagnostics;
using LibVLCSharp.Shared;
using TeleMonocle.Core;

namespace TeleMonocle.Media;

public sealed class NativePlayback : IAsyncDisposable
{
    private readonly LibVLC _engine;
    private LibVLCSharp.Shared.Media? _media;
    private bool _firstFrameLogged;
    public MediaPlayer Player { get; }
    public event EventHandler? MusicMetadataChanged;

    internal NativePlayback(LibVLC engine)
    {
        _engine = engine;
        Player = new MediaPlayer(engine) { EnableHardwareDecoding = true };
    }

    public void Open(string path, bool audioOnly)
    {
        _firstFrameLogged = false;
        _media = new LibVLCSharp.Shared.Media(_engine, Path.GetFullPath(path), FromType.FromPath);
        if (audioOnly)
        {
            _media.AddOption(":no-video");
            _media.MetaChanged += OnMusicMetadataChanged;
        }
        if (!Player.Play(_media)) throw new InvalidOperationException("The media engine could not open this file.");
    }

    public async Task RestartVideoAsync(long position, bool paused, float rate, int? audioTrack)
    {
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var pauseReady = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void OnReady(object? sender, EventArgs e) => ready.TrySetResult();
        void OnPaused(object? sender, EventArgs e) => pauseReady.TrySetResult();
        void OnError(object? sender, EventArgs e) =>
            ready.TrySetException(new InvalidOperationException("The media engine could not restart this video."));

        Player.Playing += OnReady;
        if (paused) Player.Paused += OnPaused;
        Player.EncounteredError += OnError;
        var wasMuted = Player.Mute;
        try
        {
            await Task.Run(() =>
            {
                var previous = _media ?? throw new InvalidOperationException("No video is open.");
                // At EOF the old input can remain attached even though it no longer decodes frames.
                Player.Stop();
                _media = new LibVLCSharp.Shared.Media(_engine, previous.Mrl, FromType.FromLocation);
                using var replaced = previous;
                _media.AddOption(FormattableString.Invariant($":start-time={position / 1000d}"));
                if (audioTrack is { } track) _media.AddOption(FormattableString.Invariant($":audio-track-id={track}"));
                if (paused) Player.Mute = true;
                if (!Player.Play(_media))
                    throw new InvalidOperationException("The media engine could not restart this video.");
                Player.SetRate(rate);
            }).ConfigureAwait(false);
            await ready.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
            if (paused)
            {
                var timer = Stopwatch.StartNew();
                // Pause after the new input has painted a frame so seeking at EOF doesn't leave a black surface.
                while (_media?.Statistics is not { DisplayedPictures: > 0 } && Player.State != VLCState.Ended &&
                       timer.Elapsed < TimeSpan.FromSeconds(5))
                    await Task.Delay(15).ConfigureAwait(false);
                if (Player.State == VLCState.Ended) return;
                Player.SetPause(true);
                await pauseReady.Task.WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
                if (Player.IsSeekable) Player.Time = position;
            }
        }
        finally
        {
            Player.Playing -= OnReady;
            if (paused)
            {
                Player.Paused -= OnPaused;
                Player.Mute = wasMuted;
            }
            Player.EncounteredError -= OnError;
        }
    }

    public string? ReadMetadata(MetadataType type) => _media?.Meta(type);

    private void OnMusicMetadataChanged(object? sender, MediaMetaChangedEventArgs e)
    {
        if (e.MetadataType is MetadataType.Title or MetadataType.Artist or MetadataType.Album)
            MusicMetadataChanged?.Invoke(this, EventArgs.Empty);
    }

    public void TraceFirstVideoFrame()
    {
        if (!StartupDiagnostics.Enabled || _firstFrameLogged || _media?.Statistics is not { DisplayedPictures: > 0 } stats) return;
        _firstFrameLogged = true;
        StartupDiagnostics.Write($"First displayed video frame observed: decoded={stats.DecodedVideo}, displayed={stats.DisplayedPictures}, time={Player.Time}ms");
    }

    public async ValueTask DisposeAsync()
    {
        // LibVLC stop can wait for decoder threads; never block the UI or a VLC callback.
        await Task.Run(() =>
        {
            StartupDiagnostics.Write("Native playback stop started");
            Player.Stop();
            StartupDiagnostics.Write("Native playback stop completed");
            Player.Dispose();
            if (_media is not null) _media.MetaChanged -= OnMusicMetadataChanged;
            _media?.Dispose();
        });
    }
}
