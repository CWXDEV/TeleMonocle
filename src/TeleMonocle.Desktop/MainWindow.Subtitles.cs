using Avalonia.Controls;
using Avalonia.Interactivity;
using LibVLCSharp.Shared;
using LibVLCSharp.Shared.Structures;
using TeleMonocle.Core;

namespace TeleMonocle.Desktop;

public sealed partial class MainWindow
{
    private TrackDescription[] _subtitleTracks = [];
    private int? _subtitleTrackOverride;
    private bool _refreshingSubtitleTracks;

    private void RestartForSubtitleStyleClick(object? sender, RoutedEventArgs e)
    {
        if (_closing || _viewModel.IsBusy || _viewModel.IsExporting) return;
        try
        {
            if (!_preferences.Save()) throw new IOException("Could not save subtitle settings.");

            var position = _videoRestart?.Position ?? (_playback is null ? 0 : SeekPosition);
            if (_duration > TimeSpan.Zero) position = Math.Min(position, (long)_duration.TotalMilliseconds - 1);
            // The restarted app reopens the original file: request its track ids, not the mixed copy's.
            var audioTrack = OriginalAudioTrackId;
            var subtitleIndex = SubtitleTrackBox.SelectedIndex;
            int? subtitleTrack = subtitleIndex == 0 ? -1 :
                subtitleIndex > 0 && subtitleIndex <= _subtitleTracks.Length ? _subtitleTracks[subtitleIndex - 1].Id : null;
            var playing = _videoRestart?.Play ?? (_viewModel.IsPlaying && _playback?.Player.State != VLCState.Ended);
            Program.Restart(new PlaybackRestartState(
                _path, _viewModel.Queue.Select(entry => entry.Path).ToArray(), _queueIndex, Math.Max(0, position),
                playing, SelectedSpeed, audioTrack, _mixedSource is null ? _subtitleTrackOverride ?? subtitleTrack : null,
                WindowState == WindowState.FullScreen));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or
            InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            _viewModel.Status = "Could not restart TeleMonocle. " + exception.Message;
            return;
        }
        Close();
    }

    private async Task RestoreAfterRestartAsync(PlaybackRestartState restart)
    {
        var speed = restart.Speed ?? (restart.SpeedIndex switch { 0 => .5f, 1 => .75f, 3 => 1.5f, 4 => 2f, _ => 1f });
        if (SpeedBox.Items.Contains(speed)) SpeedBox.SelectedItem = speed;
        if (restart.Path is { } path && MediaFile.Classify(path) is { } kind)
        {
            var queue = GetQueueEntries(restart.Queue.Take(restart.QueueIndex)).ToList();
            var index = queue.Count;
            queue.Add(new MediaQueueEntry(path, kind));
            queue.AddRange(GetQueueEntries(restart.Queue.Skip(restart.QueueIndex + 1)));
            await RequestOpenAsync(path, index, queue, restart);
        }
        if (!_closing && restart.FullScreen && WindowState != WindowState.FullScreen)
            FullscreenClick(this, new RoutedEventArgs());
    }

    private void ResetSubtitleTracks(bool keepVideoSurface)
    {
        _subtitleTrackOverride = null;
        SubtitleTrackButton.Flyout?.Hide();
        if (keepVideoSurface) return;
        _subtitleTracks = [];
        SubtitleTrackButton.IsVisible = false;
        SubtitleTrackBox.ItemsSource = null;
    }

    private void RefreshSubtitleTracks(MediaPlayer player)
    {
        if (_videoEnded || player.State == VLCState.Ended) return;

        var tracks = player.SpuDescription.Where(track => track.Id >= 0).ToArray();
        if (tracks.Length == 0 && _videoRestart is not null) return;

        _refreshingSubtitleTracks = true;
        try
        {
            if (!tracks.SequenceEqual(_subtitleTracks))
            {
                _subtitleTracks = tracks;
                SubtitleTrackButton.IsVisible = tracks.Length > 0;
                SubtitleTrackBox.ItemsSource = tracks.Select((track, index) =>
                    string.IsNullOrWhiteSpace(track.Name) ? $"Track {index + 1}" : track.Name).Prepend("Off").ToArray();
            }

            var active = player.Spu;
            SubtitleTrackBox.SelectedIndex = active < 0 ? 0 : Array.FindIndex(tracks, track => track.Id == active) + 1;
        }
        finally { _refreshingSubtitleTracks = false; }
    }

    private void SubtitleTrackChanged(object? sender, SelectionChangedEventArgs e)
    {
        var index = SubtitleTrackBox.SelectedIndex;
        if (_refreshingSubtitleTracks || _viewModel.IsBusy || _playback?.Player is not { } player ||
            index < 0 || index > _subtitleTracks.Length) return;

        var trackId = index == 0 ? -1 : _subtitleTracks[index - 1].Id;
        if (_videoEnded || player.State == VLCState.Ended || player.Spu == trackId || player.SetSpu(trackId))
        {
            _subtitleTrackOverride = trackId;
            return;
        }

        RefreshSubtitleTracks(player);
        _viewModel.Status = "Could not switch subtitles. Start playback and try again.";
    }
}
