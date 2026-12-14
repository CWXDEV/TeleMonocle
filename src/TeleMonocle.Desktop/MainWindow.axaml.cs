using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Chrome;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using LibVLCSharp.Shared;
using LibVLCSharp.Shared.Structures;
using TeleMonocle.Core;
using TeleMonocle.Desktop.Images;
using TeleMonocle.Media;
using TeleMonocle.Desktop.Platforms;
using Microsoft.Win32;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace TeleMonocle.Desktop;

public sealed partial class MainWindow : Window
{
    private readonly MainViewModel _viewModel = new();
    private readonly PlayerPreferencesPersistence _preferences;
    private readonly SemaphoreSlim _openGate = new(1, 1);
    private readonly DispatcherTimer _playbackTimer = new() { Interval = PlaybackRefreshInterval };
    private readonly DispatcherTimer _seekTimer = new() { Interval = TimeSpan.FromMilliseconds(150) };
    private readonly PlaybackClock _playbackClock = new();
    private CancellationTokenSource? _openCancellation;
    private CancellationTokenSource? _exportCancellation;
    private Task _openTask = Task.CompletedTask;
    private Task _exportTask = Task.CompletedTask;
    private NativePlayback? _playback;
    private TrackDescription[] _audioTracks = [];
    private bool _refreshingAudioTracks;
    private NativePlaybackEngine? _playbackEngine;
    private PlaybackVideoView? _videoView;
    private LoadedImage? _image;
    private string? _path;
    private MediaKind? _kind;
    private TimeSpan _duration;
    private (long Tenths, TimeSpan Duration)? _positionText;
    private bool _updatingPosition;
    private bool _initialized;
    private bool _closing;
    private bool _allowClose;
    private WindowState _previousWindowState;

    public MainWindow() : this(initialPath: null) { }

    internal MainWindow(PlaybackRestartState restart) : this(initialPath: null)
    {
        Opened += async (_, _) => await RestoreAfterRestartAsync(restart);
    }

    public MainWindow(string? initialPath, IReadOnlyList<string>? initialMusic = null, string[]? initialSelection = null)
    {
        InitializeComponent();
        SpeedBox.ItemsSource = new[] { .25f, .5f, .75f, 1f, 1.25f, 1.5f, 1.75f, 2f };
        SpeedBox.SelectedItem = 1f;
        if (OperatingSystem.IsWindows())
        {
            ExtendClientAreaToDecorationsHint = true;
            WindowDecorations = WindowDecorations.BorderOnly;
            WindowButtons.IsVisible = true;
        }
        _preferences = PlayerPreferencesPersistence.Attach(this, _viewModel, PlayerPreferencesPersistence.CurrentUserStore());
        if (OperatingSystem.IsWindows() && Environment.ProcessPath is { } executable)
            _viewModel.IsRegisteredForOpenWith = new WindowsFileAssociations(Registry.CurrentUser).IsRegistered(executable);
        DataContext = _viewModel;
        _viewModel.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(MainViewModel.Volume)) _playback?.SetVolume((int)Math.Round(_viewModel.Volume));
        };
        WirePlaybackPointerInput();
        InitializeUpdates();
        _initialized = true;
        WirePlaybackBar();
        WireFullscreenChrome();
        WireTrimTimeline();
        WireCropOutline();
        WireVideoOpenRequests();
        _playbackTimer.Tick += (_, _) => UpdatePlayback();
        _seekTimer.Tick += (_, _) =>
        {
            _seekTimer.Stop();
            SeekTo((long)PositionSlider.Value);
        };
        AddHandler(DragDrop.DragOverEvent, DragOver);
        AddHandler(DragDrop.DropEvent, Drop);
        AddHandler(KeyDownEvent, HandleSelectionKeys, RoutingStrategies.Tunnel);
        AddHandler(KeyDownEvent, HandlePlayPauseKey, RoutingStrategies.Tunnel);
        KeyDown += HandleKeyDown;
        PropertyChanged += (_, e) =>
        {
            if (e.Property != WindowStateProperty) return;
            var fullscreen = WindowState == WindowState.FullScreen;
            WindowDecorationProperties.SetElementRole(TitleBar, fullscreen
                ? WindowDecorationsElementRole.User : WindowDecorationsElementRole.TitleBar);
            WindowButtons.IsVisible = OperatingSystem.IsWindows() && !fullscreen;
            ApplyFullscreenChrome(fullscreen);
            var maximized = WindowState == WindowState.Maximized;
            MaximizeIcon.IsVisible = !maximized;
            RestoreIcon.IsVisible = maximized;
            var maximizeLabel = maximized ? "Restore" : "Maximize";
            ToolTip.SetTip(ToggleMaximizeButton, maximizeLabel);
            Avalonia.Automation.AutomationProperties.SetName(ToggleMaximizeButton, maximizeLabel);
            if (WindowState == WindowState.Minimized)
            {
                HidePlaybackFeedback();
                if (_kind == MediaKind.Video) Pause();
            }
            SyncVideoControlsPopup();
            UpdateCropOutline();
        };
        Opened += async (_, _) =>
        {
            if (initialMusic is { Count: > 0 }) await AppendQueueAsync(initialMusic);
            else if (initialMusic is not null) _viewModel.Status = "Select supported music files to start a queue.";
            else if (initialSelection is not null) await OpenSelectionAsync(initialSelection);
            else if (initialPath is not null) await RequestOpenAsync(initialPath);
        };
        Closing += async (_, e) =>
        {
            if (_allowClose) return;
            e.Cancel = true;
            if (_closing) return;
            _closing = true;
            StopVideoOpenRequests();
            SyncVideoControlsPopup();
            UpdateCropOutline();
            _openCancellation?.Cancel();
            _exportCancellation?.Cancel();
            _updateCancellation?.Cancel();
            try
            {
                await Task.WhenAll(_openTask, _exportTask, _updateTask);
                // A cancelled older open can outlive a newer request that failed validation.
                await _openGate.WaitAsync();
                try
                {
                    await ReleaseMediaAsync();
                    if (_playbackEngine is not null) await _playbackEngine.DisposeAsync();
                }
                finally { _openGate.Release(); }
            }
            finally { _allowClose = true; Close(); }
        };
    }

    private async void OpenClick(object? sender, RoutedEventArgs e)
    {
        if (_closing || _viewModel.IsExporting) return;
        try
        {
            var paths = await PickMediaFilesAsync("Open images, videos or music");
            if (paths.Length > 0) await OpenSelectionAsync(paths);
        }
        catch (Exception exception) { _viewModel.Status = UserMessage(exception); }
    }

    private Task RequestOpenAsync(string path, int? queueIndex = null, IReadOnlyList<MediaQueueEntry>? replacementQueue = null,
        PlaybackRestartState? resume = null)
    {
        StartupDiagnostics.Write("Open requested: " + path);
        if (_closing) return Task.CompletedTask;
        if (_viewModel.IsExporting) { _viewModel.Status = "Finish or cancel the export before opening another file."; return Task.CompletedTask; }
        _openCancellation?.Cancel();
        var cancellation = new CancellationTokenSource();
        _openCancellation = cancellation;
        _openTask = OpenPathAsync(path, queueIndex, replacementQueue, cancellation, resume);
        return _openTask;
    }

    private async Task OpenPathAsync(string path, int? queueIndex, IReadOnlyList<MediaQueueEntry>? replacementQueue,
        CancellationTokenSource cancellation, PlaybackRestartState? resume)
    {
        var entered = false;
        var token = cancellation.Token;
        _viewModel.IsBusy = true;
        try
        {
            path = Path.GetFullPath(path);
            if (!File.Exists(path)) throw new FileNotFoundException("The file no longer exists.");
            var kind = MediaFile.Classify(path) ?? throw new NotSupportedException("This file type is not supported yet.");
            await _openGate.WaitAsync(token);
            entered = true;
            StartupDiagnostics.Write("Open gate acquired");
            token.ThrowIfCancellationRequested();
            if (replacementQueue is not null)
                ReplaceQueue(replacementQueue, queueIndex ?? 0);
            else if (queueIndex is { } index)
                SetQueueIndex(index);
            else
                ReplaceQueue([new MediaQueueEntry(path, kind)], 0);
            _viewModel.Status = "";
            await ReleaseMediaAsync(keepVideoSurface: kind == MediaKind.Video && _viewModel.IsVideo);
            StartupDiagnostics.Write("Previous media released");
            token.ThrowIfCancellationRequested();
            _path = path;
            _kind = kind;
            _viewModel.FileName = Path.GetFileName(path);
            _viewModel.Information = $"{kind}\n\n{path}\n\n{new FileInfo(path).Length / 1_048_576d:0.##} MiB";
            if (kind == MediaKind.Image)
            {
                var loaded = await ImageLoader.LoadAsync(path, token);
                if (token.IsCancellationRequested) { loaded.Bitmap.Dispose(); token.ThrowIfCancellationRequested(); }
                _image = loaded;
                ImageView.Bitmap = loaded.Bitmap;
                _viewModel.IsImage = true;
                _viewModel.Information += $"\n\n{loaded.OriginalWidth:N0} × {loaded.OriginalHeight:N0} pixels";
                if (loaded.IsAnimated) _viewModel.Information += "\n\nShowing the first frame of this animation.";
            }
            else
            {
                var subtitleFont = _viewModel.SubtitleFont;
                var subtitleSize = (SubtitleSize)_viewModel.SubtitleSizeIndex;
                var boldSubtitles = _viewModel.BoldSubtitles;
                var session = await Task.Run(() =>
                {
                    // LibVLC engine recreation leaks Windows handles; keep it until the window closes.
                    _playbackEngine ??= new NativePlaybackEngine(subtitleFont, subtitleSize, boldSubtitles,
                        PortablePackage.HasBundledVlcCache(AppContext.BaseDirectory));
                    return _playbackEngine.CreateSession();
                }, token);
                if (token.IsCancellationRequested) { await session.DisposeAsync(); token.ThrowIfCancellationRequested(); }
                _playback = session;
                StartupDiagnostics.Write("Playback session created");
                session.Player.EncounteredError += (_, _) => PlaybackError(session);
                session.Player.EndReached += (_, _) => PlaybackEnded(session);
                if (kind == MediaKind.Video)
                {
                    session.Player.Playing += (_, _) => PlaybackTracksChanged(session);
                    session.Player.ESAdded += (_, _) => PlaybackTracksChanged(session);
                    session.Player.ESDeleted += (_, _) => PlaybackTracksChanged(session);
                    session.Player.ESSelected += (_, _) => PlaybackTracksChanged(session);
                }
                else
                {
                    _viewModel.MusicTitle = Path.GetFileNameWithoutExtension(path);
                    session.Player.Playing += (_, _) => MusicMetadataChanged(session);
                    session.MusicMetadataChanged += (_, _) => MusicMetadataChanged(session);
                }
                _viewModel.IsVideo = kind == MediaKind.Video;
                _viewModel.IsAudio = kind == MediaKind.Audio;
                _viewModel.IsMedia = true;
                if (kind == MediaKind.Video)
                {
                    if (_videoView is null)
                    {
                        _videoView = new PlaybackVideoView(VolumeWheelChanged, PlaybackSurfaceClicked, PlaybackPointerMoved);
                        VideoContainer.Content = _videoView;
                        UpdateVideoControlsPlacement();
                    }
                    await Dispatcher.UIThread.InvokeAsync(() => _videoView.MediaPlayer = session.Player, DispatcherPriority.Loaded, token);
                    StartupDiagnostics.Write("Video surface attached");
                }
                token.ThrowIfCancellationRequested();
                session.SetVolume((int)Math.Round(_viewModel.Volume));
                if (resume is null)
                {
                    session.Open(path, kind == MediaKind.Audio);
                    session.Player.SetRate(SelectedSpeed);
                    _viewModel.IsPlaying = true;
                }
                else
                {
                    _subtitleTrackOverride = resume.SubtitleTrack;
                    await session.ResumeAsync(path, kind == MediaKind.Audio, resume.Position, !resume.Playing, SelectedSpeed,
                        resume.AudioTrack, resume.SubtitleTrack);
                    token.ThrowIfCancellationRequested();
                    _videoEnded = kind == MediaKind.Video && session.Player.State == VLCState.Ended;
                    _viewModel.IsPlaying = resume.Playing && session.Player.State != VLCState.Ended;
                    UpdatePlayback();
                    if (!_viewModel.IsPlaying && _duration > TimeSpan.Zero)
                    {
                        var position = Math.Min(resume.Position, (long)_duration.TotalMilliseconds);
                        SetPositionSlider(position);
                        ShowPosition(position);
                    }
                }
                StartupDiagnostics.Write("Playback Open returned");
                if (_viewModel.IsPlaying) StartPlaybackUpdates();
            }
            _viewModel.IsEmpty = false;
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            if (entered) await ReleaseMediaAsync();
        }
        catch (Exception exception)
        {
            if (!token.IsCancellationRequested)
            {
                if (entered) await ReleaseMediaAsync();
                _viewModel.Status = UserMessage(exception);
            }
        }
        finally
        {
            if (entered) _openGate.Release();
            if (ReferenceEquals(_openCancellation, cancellation)) { _openCancellation = null; _viewModel.IsBusy = false; }
            cancellation.Dispose();
        }
    }

    private async Task ReleaseMediaAsync(bool keepVideoSurface = false)
    {
        HidePlaybackFeedback();
        StopPlaybackUpdates();
        _seekTimer.Stop();
        var session = _playback;
        _playback = null;
        _videoEnded = false;
        ResetCrop();
        _viewModel.MusicTitle = "";
        _viewModel.MusicArtist = _viewModel.MusicAlbum = null;
        _duration = TimeSpan.Zero;
        ResetTrim();
        ShowPosition(0);
        ImageView.Bitmap = null;
        _image?.Bitmap.Dispose();
        _image = null;
        if (_videoView is not null) _videoView.MediaPlayer = null;
        ResetTrackSelection(keepVideoSurface);
        if (!keepVideoSurface)
        {
            _viewModel.IsImage = _viewModel.IsVideo = _viewModel.IsAudio = _viewModel.IsMedia = _viewModel.IsPlaying = false;
            _viewModel.IsEmpty = true;
            VideoContainer.Content = null;
            _videoView = null;
            UpdateVideoControlsPlacement();
        }
        _path = null;
        _kind = null;
        _updatingPosition = true;
        PositionSlider.Value = 0;
        PositionSlider.Maximum = 1;
        _updatingPosition = false;
        await _cropProbeTask;
        if (session is not null) await session.DisposeAsync();
    }

    private void ResetTrackSelection(bool keepVideoSurface)
    {
        AudioTrackBox.IsDropDownOpen = false;
        ResetSubtitleTracks(keepVideoSurface);
        if (keepVideoSurface) return;
        _audioTracks = [];
        AudioTrackBox.ItemsSource = null;
        AudioTrackBox.IsVisible = false;
    }

    private void PlaybackError(NativePlayback session) => Dispatcher.UIThread.Post(() =>
    {
        if (_closing || _viewModel.IsBusy || !ReferenceEquals(session, _playback)) return;
        StopPlaybackUpdates();
        _viewModel.IsPlaying = false;
        if (_viewModel.IsVideo) ResetTrackSelection(keepVideoSurface: false);
        _viewModel.Status = "This file could not be played. It may be damaged or use an unavailable codec.";
    });

    private void PlaybackEnded(NativePlayback session) => Dispatcher.UIThread.Post(async () =>
    {
        if (_closing || _viewModel.IsBusy || !ReferenceEquals(session, _playback)) return;
        if (_kind == MediaKind.Video)
        {
            _videoEnded = true;
            if (_videoRestart is not null) return;
            if (!_seekTimer.IsEnabled && !PositionSlider.IsScrubbing)
            {
                var end = PlaybackTrimBounds?.End ?? TrimLength;
                SetPositionSlider(end);
                ShowPosition(end);
            }
        }
        StopPlaybackUpdates();
        _viewModel.IsPlaying = false;
        if (_kind == MediaKind.Audio) await PlayNextQueuedSongAsync();
    });

    private void UpdatePlayback()
    {
        if (_playback is null) return;
        _playback.TraceFirstVideoFrame();
        var player = _playback.Player;
        var playing = player.IsPlaying;
        if (_viewModel.IsVideo) UpdatePlaybackBar(playing);
        var length = player.Length;
        if (length > 0 && length != _duration.TotalMilliseconds)
            UpdatePlaybackDuration(length);
        var time = Math.Max(0, player.Time);
        var position = _playbackClock.Update(time, Stopwatch.GetTimestamp(), playing ? player.Rate : 0);
        if (_duration > TimeSpan.Zero) position = Math.Min(position, (long)_duration.TotalMilliseconds);
        if (PlaybackTrimBounds is { } trim)
        {
            if (_seekTimer.IsEnabled || PositionSlider.IsScrubbing)
            {
                ShowPosition((long)PositionSlider.Value);
                return;
            }
            if (playing && position >= trim.End)
            {
                Pause();
                SeekTo(trim.End);
                return;
            }
            position = Math.Clamp(position, trim.Start, trim.End);
        }
        if (!_seekTimer.IsEnabled && !PositionSlider.IsScrubbing)
        {
            SetPositionSlider(position);
        }
        ShowPosition(position);
    }

    internal void UpdatePlaybackDuration(long milliseconds)
    {
        _duration = TimeSpan.FromMilliseconds(milliseconds);
        PositionSlider.Maximum = milliseconds;
        UpdateTrimDuration();
    }

    private static string PlaybackTimestamp(TimeSpan value) =>
        value.ToString(value.Days == 0 ? @"hh\:mm\:ss\.f" : @"d\.hh\:mm\:ss\.f");

    private void ShowPosition(long milliseconds)
    {
        var display = (milliseconds / 100, _duration);
        if (_positionText == display) return;
        _positionText = display;
        _viewModel.PositionText = $"{PlaybackTimestamp(TimeSpan.FromMilliseconds(milliseconds))} / {PlaybackTimestamp(_duration)}";
    }

    private void SetPositionSlider(long milliseconds)
    {
        _updatingPosition = true;
        PositionSlider.Value = milliseconds;
        _updatingPosition = false;
    }

    private void SeekTo(long milliseconds)
    {
        if (_playback is not { } session || _duration <= TimeSpan.Zero) return;
        _seekTimer.Stop();
        var (start, end) = PlaybackTrimBounds ?? (0L, (long)_duration.TotalMilliseconds);
        var target = Math.Clamp(milliseconds, start, end);
        if (VideoNeedsRestart(session))
        {
            _ = RestartVideoAsync(session, target, _videoRestart?.Play ?? false);
            return;
        }
        if (!session.Player.IsSeekable) return;
        session.Player.Time = PlaybackTrimBounds is not null ? Math.Min(target, TrimLength - 1) : target;
        _playbackClock.Reset();
        SetPositionSlider(target);
        ShowPosition(target);
    }

    private void PlaybackTracksChanged(NativePlayback session) => Dispatcher.UIThread.Post(() =>
    {
        var player = session.Player;
        if (!ReferenceEquals(_playback, session) || player.State is not (VLCState.Playing or VLCState.Paused)) return;
        RefreshAudioTracks(player);
        RefreshSubtitleTracks(player);
    });

    private void RefreshAudioTracks(MediaPlayer player)
    {
        var tracks = player.AudioTrackDescription.Where(track => track.Id >= 0).ToArray();
        if (tracks.Length == 0 && _videoRestart is not null) return;

        _refreshingAudioTracks = true;
        try
        {
            if (!tracks.SequenceEqual(_audioTracks))
            {
                _audioTracks = tracks;
                AudioTrackBox.ItemsSource = tracks.Select((track, index) =>
                    string.IsNullOrWhiteSpace(track.Name) ? $"Audio {index + 1}" : $"Audio {index + 1} · {track.Name}").ToArray();
                AudioTrackBox.IsVisible = tracks.Length > 1;
            }
            var selected = Array.FindIndex(tracks, track => track.Id == player.AudioTrack);
            AudioTrackBox.SelectedIndex = selected;
        }
        finally { _refreshingAudioTracks = false; }
    }

    private void AudioTrackChanged(object? sender, SelectionChangedEventArgs e)
    {
        var index = AudioTrackBox.SelectedIndex;
        if (_refreshingAudioTracks || _viewModel.IsBusy || _playback?.Player is not { } player ||
            index < 0 || index >= _audioTracks.Length) return;
        if (player.SetAudioTrack(_audioTracks[index].Id))
            return;
        RefreshAudioTracks(player);
        _viewModel.Status = "Could not switch the audio track. Start playback and try again.";
    }

    private void Pause()
    {
        if (_videoRestart is { } restart) _videoRestart = (restart.Position, false);
        else _playback?.Player.SetPause(true);
        StopPlaybackUpdates();
        _viewModel.IsPlaying = false;
    }

    private async void PlayClick(object? sender, RoutedEventArgs e) => await TogglePlaybackAsync();

    private async Task TogglePlaybackAsync()
    {
        if (_playback is not { } session || _viewModel.IsBusy || _closing) return;
        if (VideoNeedsRestart(session))
        {
            var position = _videoRestart?.Position ?? (_seekTimer.IsEnabled ? (long)PositionSlider.Value : PlaybackTrimBounds?.Start ?? 0);
            await RestartVideoAsync(session, position, play: !(_videoRestart?.Play ?? false));
            return;
        }
        if (_kind == MediaKind.Audio && _playback.Player.State == VLCState.Ended && _path is { } path)
        {
            await RequestOpenAsync(path, _queueIndex);
            return;
        }
        if (_playback.Player.IsPlaying) { Pause(); return; }
        if (PlaybackTrimBounds is { } trim)
        {
            var position = (long)PositionSlider.Value;
            SeekTo(position >= trim.End ? trim.Start : position);
        }
        _playback.Player.Play();
        _viewModel.IsPlaying = true;
        StartPlaybackUpdates();
    }

    private void PlaybackPositionChanged(object? sender, RangeBaseValueChangedEventArgs e)
    {
        if (!_initialized || _updatingPosition || _playback is null) return;
        if (_trimDrag is not null && _seekTimer.IsEnabled) return;
        _seekTimer.Stop();
        _seekTimer.Start();
    }

    private void RegisterOpenWithClick(object? sender, RoutedEventArgs e) => UpdateOpenWith(remove: false);
    private void UnregisterOpenWithClick(object? sender, RoutedEventArgs e) => UpdateOpenWith(remove: true);

    private void AddToStartMenuClick(object? sender, RoutedEventArgs e)
    {
        if (!OperatingSystem.IsWindows() || Environment.ProcessPath is not { } executable) return;
        try
        {
            WindowsStartMenu.AddShortcut(executable);
            _viewModel.Status = "Added TeleMonocle to the Start menu.";
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or COMException)
        {
            _viewModel.Status = "Could not add TeleMonocle to the Start menu. " + error.Message;
        }
    }

    private void UpdateOpenWith(bool remove)
    {
        if (!OperatingSystem.IsWindows() || Environment.ProcessPath is not { } executable) return;
        try
        {
            var associations = new WindowsFileAssociations(Registry.CurrentUser);
            if (remove)
            {
                if (!associations.Unregister(executable))
                {
                    _viewModel.IsRegisteredForOpenWith = false;
                    _viewModel.Status = "A different build currently owns the Open with registration.";
                    return;
                }
            }
            else associations.Register(executable);
            WindowsFileAssociations.NotifyShell();
            _viewModel.IsRegisteredForOpenWith = !remove;
            _viewModel.Status = remove ? "Removed from Windows Open with." : "Added to Windows Open with.";
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException or System.Security.SecurityException)
        { _viewModel.Status = exception.Message; }
    }

    private float SelectedSpeed => SpeedBox.SelectedItem is float speed ? speed : 1f;
    private void SpeedChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_initialized) _playback?.Player.SetRate(SelectedSpeed);
    }

    private void TrimModeChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (!_initialized) return;
        _viewModel.TrimNote = TrimModeBox.SelectedIndex == 0
            ? "Fast copy keeps original quality and tracks. Cuts may shift to nearby keyframes."
            : "Accurate export re-encodes video with the selected audio track. Extra tracks, subtitles and metadata are omitted. HDR is unsupported.";
    }

    private async void ExportClick(object? sender, RoutedEventArgs e)
    {
        if (_viewModel.IsExporting || _viewModel.IsBusy || _path is null || _kind != MediaKind.Video) return;
        _exportTask = ExportAsync();
        await _exportTask;
    }

    private async Task ExportAsync()
    {
        try
        {
            var source = _path!;
            var range = ReadTrimRange();
            var endAtSourceDuration = _trimEnd is null;
            var crop = ReadCrop();
            var mode = crop is null && TrimModeBox.SelectedIndex == 0 ? TrimMode.FastCopy : TrimMode.Accurate;
            var audioIndex = AudioTrackBox.SelectedIndex;
            var audioTrack = mode == TrimMode.Accurate && audioIndex >= 0 && audioIndex < _audioTracks.Length
                ? new AudioTrackSelection(audioIndex, _audioTracks.Length)
                : null;
            var exporter = new FFmpegExporter(MediaTools.Discover());
            var extension = mode == TrimMode.FastCopy ? Path.GetExtension(source).ToLowerInvariant() : ".mp4";
            _viewModel.IsExporting = true;
            using var cancellation = new CancellationTokenSource();
            _exportCancellation = cancellation;
            var destination = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
            {
                Title = crop is null ? "Save trimmed copy (choose a new filename)" : "Save cropped copy (choose a new filename)",
                SuggestedFileName = Path.GetFileNameWithoutExtension(source) + (crop is null ? "-trimmed" : "-cropped") + extension,
                DefaultExtension = extension.TrimStart('.'),
                FileTypeChoices = mode == TrimMode.FastCopy
                    ? [new FilePickerFileType("Original container") { Patterns = ["*" + extension] }]
                    : [new FilePickerFileType("MP4 video") { Patterns = ["*.mp4"] }, new FilePickerFileType("WebM video") { Patterns = ["*.webm"] }]
            });
            cancellation.Token.ThrowIfCancellationRequested();
            if (destination?.TryGetLocalPath() is not { } path) return;
            Pause();
            _viewModel.ExportProgress = 0;
            _viewModel.Status = "";
            var request = new TrimRequest(source, path, range, mode)
            {
                AudioTrack = audioTrack,
                Crop = crop,
                EndAtSourceDuration = endAtSourceDuration
            };
            await exporter.ExportAsync(request, new Progress<double>(fraction =>
            {
                if (!ReferenceEquals(_exportCancellation, cancellation) || cancellation.IsCancellationRequested) return;
                _viewModel.ExportProgress = fraction * 100;
            }), cancellation.Token);
            _viewModel.Status = "Saved " + path;
        }
        catch (OperationCanceledException) { _viewModel.Status = "Export cancelled. The original file is unchanged."; }
        catch (Exception exception) { _viewModel.Status = UserMessage(exception); }
        finally { _exportCancellation = null; _viewModel.IsExporting = false; }
    }

    private void CancelExportClick(object? sender, RoutedEventArgs e) => _exportCancellation?.Cancel();
    private void DismissStatusClick(object? sender, RoutedEventArgs e) => _viewModel.Status = "";
    private void InfoClick(object? sender, RoutedEventArgs e) => _viewModel.ShowInformation = !_viewModel.ShowInformation;
    private void MinimizeClick(object? sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    private void MaximizeClick(object? sender, RoutedEventArgs e) =>
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    private void CloseClick(object? sender, RoutedEventArgs e) => Close();
    private void FullscreenClick(object? sender, RoutedEventArgs e)
    {
        if (WindowState == WindowState.FullScreen) WindowState = _previousWindowState;
        else { _previousWindowState = WindowState; WindowState = WindowState.FullScreen; }
    }
    private async void FitClick(object? sender, RoutedEventArgs e)
    {
        if (_viewModel.IsBusy) return;
        if (_image is { IsPreview: false } image && _path is { } path && Math.Max(image.OriginalWidth, image.OriginalHeight) > 1600)
            await RequestOpenAsync(path, _queueIndex);
        else ImageView.Fit();
    }
    private async void ActualSizeClick(object? sender, RoutedEventArgs e)
    {
        if (_image is null || _path is null || _viewModel.IsBusy) return;
        if (!_image.IsPreview) { ImageView.ActualSize(); return; }
        var path = _path;
        var cancellation = new CancellationTokenSource();
        _openCancellation = cancellation;
        _viewModel.IsBusy = true;
        var operation = LoadFullImageAsync(path, cancellation);
        _openTask = operation;
        await operation;
    }

    private async Task LoadFullImageAsync(string path, CancellationTokenSource cancellation)
    {
        var entered = false;
        try
        {
            await _openGate.WaitAsync(cancellation.Token);
            entered = true;
            _viewModel.Status = "Loading original pixels…";
            var loaded = await ImageLoader.LoadAsync(path, cancellation.Token, 32_768);
            if (cancellation.IsCancellationRequested || _path != path)
            { loaded.Bitmap.Dispose(); return; }
            var previous = _image;
            _image = loaded;
            ImageView.Bitmap = loaded.Bitmap;
            previous?.Bitmap.Dispose();
            ImageView.ActualSize();
            _viewModel.Status = "";
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
        catch (Exception exception) { _viewModel.Status = UserMessage(exception); }
        finally
        {
            if (entered) _openGate.Release();
            if (ReferenceEquals(_openCancellation, cancellation)) { _openCancellation = null; _viewModel.IsBusy = false; }
            cancellation.Dispose();
        }
    }
    private void ZoomInClick(object? sender, RoutedEventArgs e) => ImageView.Zoom(1.25);
    private void ZoomOutClick(object? sender, RoutedEventArgs e) => ImageView.Zoom(.8);
    private async void PreviousClick(object? sender, RoutedEventArgs e) => await NavigateFileAsync(-1);
    private async void NextClick(object? sender, RoutedEventArgs e) => await NavigateFileAsync(1);

    private async Task NavigateFileAsync(int direction)
    {
        if (_closing || _viewModel.IsBusy || _viewModel.IsExporting) return;
        if (!_viewModel.HasFileSelection)
        {
            await NavigateImageAsync(direction);
            return;
        }
        for (var index = _queueIndex + direction; index >= 0 && index < _viewModel.Queue.Count; index += direction)
        {
            if (!File.Exists(_viewModel.Queue[index].Path)) continue;
            await OpenQueueItemAsync(index);
            return;
        }
        _viewModel.Status = direction > 0 ? "No later file in the queue." : "No earlier file in the queue.";
    }

    private async void HandleSelectionKeys(object? sender, KeyEventArgs e)
    {
        if (!_viewModel.HasFileSelection || e.Key is not (Key.Left or Key.Right) ||
            e.Source is TextBox or ComboBox || MediaQueueList.IsKeyboardFocusWithin ||
            (_kind != MediaKind.Image && !e.KeyModifiers.HasFlag(KeyModifiers.Alt)))
            return;
        e.Handled = true;
        await NavigateFileAsync(e.Key == Key.Left ? -1 : 1);
    }

    private async Task NavigateImageAsync(int direction)
    {
        if (_path is null || _kind != MediaKind.Image || _viewModel.IsBusy) return;
        try
        {
            var path = _path;
            var neighbour = await Task.Run(() =>
            {
                // Scan names only, retaining one neighbour rather than a whole folder catalogue.
                string? best = null;
                foreach (var file in Directory.EnumerateFiles(Path.GetDirectoryName(path)!))
                {
                    if (MediaFile.Classify(file) != MediaKind.Image) continue;
                    var comparison = StringComparer.OrdinalIgnoreCase.Compare(file, path);
                    if (direction * comparison <= 0) continue;
                    if (best is null || direction * StringComparer.OrdinalIgnoreCase.Compare(file, best) < 0) best = file;
                }
                return best;
            });
            if (_path != path || _closing) return;
            if (neighbour is not null) await RequestOpenAsync(neighbour);
            else _viewModel.Status = direction > 0 ? "Last image in this folder." : "First image in this folder.";
        }
        catch (Exception exception) { _viewModel.Status = UserMessage(exception); }
    }

    private void DragOver(object? sender, DragEventArgs e)
    {
        e.DragEffects = !_closing && !_viewModel.IsBusy && !_viewModel.IsExporting && e.DataTransfer.Contains(DataFormat.File)
            ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private async void Drop(object? sender, DragEventArgs e)
    {
        e.Handled = true;
        if (_closing || _viewModel.IsBusy || _viewModel.IsExporting || e.DataTransfer.TryGetFiles() is not { } files)
            return;

        var paths = files.Select(file => file.TryGetLocalPath()).OfType<string>().ToArray();
        if (paths.Length == 0) return;
        if (paths.All(path => MediaFile.Classify(path) == MediaKind.Audio))
            await AppendQueueAsync(paths);
        else
            await OpenSelectionAsync(paths);
    }

    // Buttons and check boxes act on Space themselves, so a clicked toolbar button would repeat its click.
    // Take Space first, before the focused control sees it, so it always plays or pauses.
    private void HandlePlayPauseKey(object? sender, KeyEventArgs e)
    {
        if (e.Key != Key.Space || e.KeyModifiers != KeyModifiers.None || !_viewModel.IsMedia || _closing ||
            e.Source is TextBox or ComboBox or ComboBoxItem || MediaQueueList.IsKeyboardFocusWithin)
            return;
        PlayClick(this, new RoutedEventArgs());
        e.Handled = true;
    }

    private async void HandleKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.O && (e.KeyModifiers.HasFlag(KeyModifiers.Control) || e.KeyModifiers.HasFlag(KeyModifiers.Meta)))
        { OpenClick(this, new RoutedEventArgs()); e.Handled = true; return; }
        if (e.Source is TextBox or ComboBox || MediaQueueList.IsKeyboardFocusWithin || _closing) return;
        switch (e.Key)
        {
            case Key.F11: FullscreenClick(this, new RoutedEventArgs()); break;
            case Key.Escape when WindowState == WindowState.FullScreen: WindowState = _previousWindowState; break;
            case Key.I: InfoClick(this, new RoutedEventArgs()); break;
            case Key.Left when _viewModel.IsImage: await NavigateImageAsync(-1); break;
            case Key.Right when _viewModel.IsImage: await NavigateImageAsync(1); break;
            case Key.Left when _playback is not null: SeekTo(SeekPosition - 5000); break;
            case Key.Right when _playback is not null: SeekTo(SeekPosition + 5000); break;
            default: return;
        }
        e.Handled = true;
    }

    private long SeekPosition => !_playbackTimer.IsEnabled || _seekTimer.IsEnabled
        ? (long)PositionSlider.Value
        : Math.Max(0, _playback!.Player.Time);

    private static string UserMessage(Exception exception) => exception is DllNotFoundException or VLCException
        ? "The native media engine could not load. Windows builds include LibVLC; Linux requires the LibVLC runtime. " + exception.Message
        : exception.Message;
}
