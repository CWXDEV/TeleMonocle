using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Interactivity;
using LibVLCSharp.Shared;
using LibVLCSharp.Shared.Structures;
using TeleMonocle.Core;
using TeleMonocle.Media;

namespace TeleMonocle.Desktop;

public sealed partial class MainWindow
{
    // Audio tracks of the opened file, as LibVLC listed them before any mixed playback copy was attached.
    private TrackDescription[] _audioTracks = [];
    // The tracks the user has checked, and the tracks actually heard right now.
    private AudioTrackMix? _audioMix;
    private AudioTrackMix? _playingAudioMix;
    // The playback copy with the checked tracks mixed (see AudioTrackMixer), or null while the original plays.
    private string? _mixedSource;
    private bool _refreshingAudioTracks;
    private bool _switchingAudioSource;
    private CancellationTokenSource? _audioMixCancellation;
    private Task _audioMixTask = Task.CompletedTask;

    internal AudioTrackMix? AudioMix => _audioMix;

    /// <summary>The LibVLC id to request for the original file, or null while the mixed copy plays.</summary>
    private int? PlaybackAudioTrackId =>
        _mixedSource is null && _audioMix is { } mix && mix.Primary < _audioTracks.Length ? _audioTracks[mix.Primary].Id : null;

    /// <summary>The LibVLC id of the first checked track in the original file, for reopening it.</summary>
    private int? OriginalAudioTrackId =>
        _audioMix is { } mix && mix.Primary < _audioTracks.Length ? _audioTracks[mix.Primary].Id : null;

    private void ResetAudioTracks(bool keepVideoSurface)
    {
        AudioTrackButton.Flyout?.Hide();
        CancelAudioMix();
        _audioMix = _playingAudioMix = null;
        ShowAudioMixProgress(null);
        if (keepVideoSurface) return;
        _audioTracks = [];
        AudioTrackList.Children.Clear();
        AudioTrackButton.IsVisible = false;
        AudioTrackButton.Content = "Audio";
    }

    private void CancelAudioMix()
    {
        _audioMixCancellation?.Cancel();
        _audioMixCancellation = null;
    }

    private void RefreshAudioTracks(MediaPlayer player)
    {
        // The mixed copy holds a single track; keep offering the original file's tracks, also mid-switch.
        if (_mixedSource is not null || _switchingAudioSource) return;
        var tracks = player.AudioTrackDescription.Where(track => track.Id >= 0).ToArray();
        if (tracks.Length == 0 && _videoRestart is not null) return;

        if (!tracks.SequenceEqual(_audioTracks))
        {
            _audioTracks = tracks;
            _audioMix = _playingAudioMix = null;
            ShowAudioTracks(tracks.Select((track, index) =>
                string.IsNullOrWhiteSpace(track.Name) ? $"Audio {index + 1}" : $"Audio {index + 1} · {track.Name}").ToArray());
        }
        if (tracks.Length == 0) return;
        var current = Array.FindIndex(tracks, track => track.Id == player.AudioTrack);
        // Follow LibVLC's own track choice unless the user is waiting on a mix.
        if (_audioMix is null || (!_audioMix.IsMixed && current >= 0))
            _audioMix = _playingAudioMix = AudioTrackMix.Single(Math.Max(current, 0), tracks.Length);
        ShowAudioMix();
    }

    internal void ShowAudioTracks(IReadOnlyList<string> labels)
    {
        _refreshingAudioTracks = true;
        try
        {
            AudioTrackList.Children.Clear();
            for (var index = 0; index < labels.Count; index++)
            {
                var box = new CheckBox { Content = labels[index], Tag = index };
                AutomationProperties.SetName(box, labels[index]);
                box.IsCheckedChanged += AudioTrackToggled;
                AudioTrackList.Children.Add(box);
            }
            AudioTrackButton.IsVisible = labels.Count > 1;
            if (_audioMix is null && labels.Count > 0) _audioMix = _playingAudioMix = AudioTrackMix.Single(0, labels.Count);
        }
        finally { _refreshingAudioTracks = false; }
        ShowAudioMix();
    }

    private void ShowAudioMix()
    {
        _refreshingAudioTracks = true;
        try
        {
            foreach (var box in AudioTrackList.Children.OfType<CheckBox>())
                box.IsChecked = box.Tag is int index && _audioMix?.Contains(index) == true;
        }
        finally { _refreshingAudioTracks = false; }
        var label = _audioMix is { } mix ? "Audio " + string.Join(" + ", mix.Tracks.Select(track => track + 1)) : "Audio";
        AudioTrackButton.Content = label;
        AutomationProperties.SetName(AudioTrackButton, label.Replace("Audio", "Audio tracks", StringComparison.Ordinal));
    }

    private void ShowAudioMixProgress(double? fraction)
    {
        AudioMixNote.IsVisible = fraction is not null;
        if (fraction is { } value)
            AudioMixNote.Text = $"Mixing tracks… {value * 100:0}%. The current audio keeps playing until the mix is ready.";
    }

    private void AudioTrackToggled(object? sender, RoutedEventArgs e)
    {
        if (_refreshingAudioTracks || sender is not CheckBox { Tag: int index } box || _audioMix is not { } mix) return;
        var next = mix.With(index, box.IsChecked == true);
        // The last checked track stays on; mute is the way to silence playback.
        if (next.Equals(mix) || _viewModel.IsBusy || _playback is null || _path is null)
        {
            ShowAudioMix();
            return;
        }
        ApplyAudioMix(next);
    }

    internal void ApplyAudioMix(AudioTrackMix mix)
    {
        if (_playback is not { } session || _path is not { } path || mix.TrackCount != _audioTracks.Length) return;
        CancelAudioMix();
        ShowAudioMixProgress(null);
        _audioMix = mix;
        ShowAudioMix();
        if (mix.IsMixed)
        {
            _audioMixTask = MixAudioAsync(session, path, mix);
            return;
        }

        var trackId = _audioTracks[mix.Primary].Id;
        if (_mixedSource is not null)
        {
            _audioMixTask = ReturnToOriginalAudioAsync(session, path, mix, trackId);
            return;
        }
        // At the end of a video the next restart requests PlaybackAudioTrackId.
        var player = session.Player;
        if (_videoEnded || player.State == VLCState.Ended || player.AudioTrack == trackId || player.SetAudioTrack(trackId))
        {
            _playingAudioMix = mix;
            return;
        }
        _audioMix = _playingAudioMix;
        ShowAudioMix();
        _viewModel.Status = "Could not switch the audio track. Start playback and try again.";
    }

    private async Task MixAudioAsync(NativePlayback session, string path, AudioTrackMix mix)
    {
        var cancellation = new CancellationTokenSource();
        _audioMixCancellation = cancellation;
        var token = cancellation.Token;
        string? output = null;
        try
        {
            ShowAudioMixProgress(0);
            var mixer = new AudioTrackMixer(MediaTools.Discover());
            output = await mixer.MixAsync(path, mix, _duration, new Progress<double>(fraction =>
            {
                if (!token.IsCancellationRequested) ShowAudioMixProgress(fraction);
            }), token);
            token.ThrowIfCancellationRequested();
            await SwitchPlaybackSourceAsync(session, output, audioTrackId: null, token);
            output = null;
            _playingAudioMix = mix;
        }
        catch (OperationCanceledException)
        {
            if (ReferenceEquals(_audioMixCancellation, cancellation) && ReferenceEquals(session, _playback) && !_closing)
            {
                _audioMix = _playingAudioMix;
                ShowAudioMix();
            }
        }
        catch (Exception exception)
        {
            if (ReferenceEquals(_audioMixCancellation, cancellation) && !_closing)
            {
                _audioMix = _playingAudioMix;
                ShowAudioMix();
                _viewModel.Status = "Could not mix the audio tracks. " + UserMessage(exception);
            }
        }
        finally
        {
            AudioTrackMixer.TryDelete(output);
            if (ReferenceEquals(_audioMixCancellation, cancellation))
            {
                _audioMixCancellation = null;
                ShowAudioMixProgress(null);
            }
            cancellation.Dispose();
        }
    }

    private async Task ReturnToOriginalAudioAsync(NativePlayback session, string path, AudioTrackMix mix, int trackId)
    {
        try
        {
            await SwitchPlaybackSourceAsync(session, path, trackId, CancellationToken.None);
            _playingAudioMix = mix;
        }
        catch (OperationCanceledException) { }
        catch (Exception exception)
        {
            if (_closing || !ReferenceEquals(session, _playback)) return;
            _audioMix = _playingAudioMix;
            ShowAudioMix();
            _viewModel.Status = "Could not switch the audio track. " + UserMessage(exception);
        }
    }

    /// <summary>Reopens playback from another file with the same timeline, at the same position, speed and subtitles.</summary>
    private async Task SwitchPlaybackSourceAsync(NativePlayback session, string source, int? audioTrackId, CancellationToken token)
    {
        await _openGate.WaitAsync(token);
        try
        {
            if (_closing || _viewModel.IsBusy || !ReferenceEquals(session, _playback)) throw new OperationCanceledException();
            token.ThrowIfCancellationRequested();
            var player = session.Player;
            var ended = _videoEnded || player.State == VLCState.Ended;
            var position = ended || _seekTimer.IsEnabled ? (long)PositionSlider.Value : Math.Max(0, player.Time);
            if (TrimLength > 0) position = Math.Clamp(position, 0, TrimLength - 1);
            var playing = _viewModel.IsPlaying && !ended;
            var subtitleIndex = SubtitleTrackBox.SelectedIndex;

            StopPlaybackUpdates();
            _seekTimer.Stop();
            _switchingAudioSource = true;
            try { await session.ResumeAsync(source, audioOnly: false, position, paused: !playing, SelectedSpeed, audioTrackId, subtitleTrack: null); }
            finally { _switchingAudioSource = false; }
            if (!ReferenceEquals(session, _playback)) throw new OperationCanceledException();

            var previous = _mixedSource;
            _mixedSource = string.Equals(source, _path, StringComparison.Ordinal) ? null : source;
            // The previous copy was closed when the new input replaced it.
            if (previous is not null && previous != _mixedSource) AudioTrackMixer.TryDelete(previous);
            _videoEnded = player.State == VLCState.Ended;
            _viewModel.IsPlaying = playing && !_videoEnded;
            _playbackClock.Reset();

            // Track ids differ between the original and the copy, so carry the subtitle choice over by position.
            _subtitleTracks = [];
            RefreshSubtitleTracks(player);
            if (subtitleIndex == 0) { player.SetSpu(-1); _subtitleTrackOverride = -1; }
            else if (subtitleIndex > 0 && subtitleIndex <= _subtitleTracks.Length)
            {
                var subtitle = _subtitleTracks[subtitleIndex - 1].Id;
                if (player.Spu != subtitle) player.SetSpu(subtitle);
                _subtitleTrackOverride = subtitle;
            }
            else _subtitleTrackOverride = null;
            RefreshSubtitleTracks(player);

            SetPositionSlider(position);
            ShowPosition(position);
            if (_viewModel.IsPlaying) StartPlaybackUpdates();
        }
        finally { _openGate.Release(); }
    }
}
