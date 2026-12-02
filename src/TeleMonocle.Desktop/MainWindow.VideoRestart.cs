using LibVLCSharp.Shared;
using TeleMonocle.Core;
using TeleMonocle.Media;

namespace TeleMonocle.Desktop;

public sealed partial class MainWindow
{
    private bool _videoEnded;
    private (long Position, bool Play)? _videoRestart;

    private bool VideoNeedsRestart(NativePlayback session) =>
        _kind == MediaKind.Video && (_videoEnded || _videoRestart is not null || session.Player.State == VLCState.Ended);

    private async Task RestartVideoAsync(NativePlayback session, long position, bool play)
    {
        if (_closing || _viewModel.IsBusy || TrimLength <= 0) return;
        var (start, end) = PlaybackTrimBounds ?? (0L, TrimLength);
        position = Math.Clamp(position, start, end);
        if (play && position == end) position = start;
        var pending = _videoRestart is not null;
        _videoRestart = (position, play);
        _seekTimer.Stop();
        SetPositionSlider(position);
        ShowPosition(position);
        if (pending) return;

        await _openGate.WaitAsync();
        try
        {
            if (_closing || _viewModel.IsBusy || !ReferenceEquals(session, _playback) || _videoRestart is not { } request) return;
            StopPlaybackUpdates();
            _videoEnded = false;
            var index = AudioTrackBox.SelectedIndex;
            int? track = index >= 0 && index < _audioTracks.Length ? _audioTracks[index].Id : null;
            await session.RestartVideoAsync(Math.Min(request.Position, TrimLength - 1), !request.Play, SelectedSpeed, track, _subtitleTrackOverride);
            if (_closing || _viewModel.IsBusy || _videoRestart is not { } latest) return;

            var player = session.Player;
            if (_videoEnded && !player.IsPlaying && latest == request)
            {
                SetPositionSlider(end);
                ShowPosition(end);
                _viewModel.IsPlaying = false;
                return;
            }
            _videoEnded = false;
            if (latest.Position != request.Position && player.IsSeekable)
                player.Time = Math.Min(latest.Position, TrimLength - 1);
            if (latest.Play != request.Play) player.SetPause(!latest.Play);
            _viewModel.IsPlaying = latest.Play;
            if (latest.Play) StartPlaybackUpdates();
            RefreshAudioTracks(player);
            RefreshSubtitleTracks(player);
        }
        catch (Exception exception)
        {
            _videoEnded = true;
            _viewModel.IsPlaying = false;
            if (!_closing && !_viewModel.IsBusy) _viewModel.Status = UserMessage(exception);
        }
        finally
        {
            _videoRestart = null;
            _openGate.Release();
        }
    }
}
