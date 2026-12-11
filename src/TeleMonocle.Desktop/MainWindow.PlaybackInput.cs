using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;

namespace TeleMonocle.Desktop;

public sealed partial class MainWindow
{
    private static readonly Geometry VolumeIcon = Geometry.Parse(
        "M 0,6 H 4 L 10,1 V 17 L 4,12 H 0 Z M 13,5 Q 18,9 13,13 L 12,12 Q 16,9 12,6 Z M 16,2 Q 24,9 16,16 L 15,15 Q 22,9 15,3 Z");
    private static readonly Geometry MutedVolumeIcon = Geometry.Parse(
        "M 0,6 H 4 L 10,1 V 17 L 4,12 H 0 Z M 13,5 L 16,8 L 19,5 L 20,6 L 17,9 L 20,12 L 19,13 L 16,10 L 13,13 L 12,12 L 15,9 L 12,6 Z");
    private readonly DispatcherTimer _playbackFeedbackTimer = new() { Interval = TimeSpan.FromMilliseconds(750) };
    private double _volumeWheelDelta;

    private void WirePlaybackPointerInput()
    {
        _playbackFeedbackTimer.Tick += (_, _) => HidePlaybackFeedback();
        PlaybackFeedbackPopup.Opened += (_, _) =>
        {
            if (TopLevel.GetTopLevel(PlaybackFeedbackIcon) is not PopupRoot root) return;
            root.Background = Brushes.Transparent;
            root.TransparencyLevelHint = [WindowTransparencyLevel.Transparent];
        };
        AddHandler(PointerWheelChangedEvent, (_, e) =>
        {
            if (_viewModel.IsMedia && e.Source is Control source && TopLevel.GetTopLevel(source) == this)
                VolumeWheelChanged(this, e);
        }, RoutingStrategies.Tunnel);
        PlaybackBar.AddHandler(PointerWheelChangedEvent, VolumeWheelChanged, RoutingStrategies.Tunnel);
        SettingsVolumeControl.AddHandler(PointerWheelChangedEvent, VolumeWheelChanged, RoutingStrategies.Tunnel);
        CropOutlinePopup.AddHandler(PointerWheelChangedEvent, (_, e) =>
        {
            if (_viewModel.IsVideo) VolumeWheelChanged(this, e);
        }, RoutingStrategies.Tunnel);
        MediaStage.PointerReleased += PlaybackSurfaceClicked;
    }

    private async void PlaybackSurfaceClicked(object? sender, PointerReleasedEventArgs e)
    {
        if (!_viewModel.IsMedia || _viewModel.IsBusy || _closing || e.InitialPressMouseButton != MouseButton.Left) return;
        if (sender is Border overlay && TopLevel.GetTopLevel(overlay) is Window window && window != this) Activate();
        e.Handled = true;
        var wasPlaying = _viewModel.IsPlaying;
        await TogglePlaybackAsync();
        if (wasPlaying != _viewModel.IsPlaying)
            ShowPlaybackFeedback(_viewModel.IsPlaying ? PlayIcon.Data : PauseIcon.Data);
    }

    private void MuteClick(object? sender, RoutedEventArgs e)
    {
        _volumeWheelDelta = 0;
        _viewModel.ToggleMute();
    }

    private void VolumeWheelChanged(object? sender, PointerWheelEventArgs e)
    {
        if (e.Delta.Y == 0) return;
        var volume = Math.Round(_viewModel.Volume);
        _volumeWheelDelta = Math.Clamp(_volumeWheelDelta + e.Delta.Y, -volume, MainViewModel.MaximumVolume - volume);
        var steps = Math.Truncate(_volumeWheelDelta);
        _volumeWheelDelta -= steps;
        _viewModel.Volume = volume + steps;
        if (_viewModel.IsVideo) ShowPlaybackBar();
        e.Handled = true;
        ShowPlaybackFeedback(_viewModel.IsMuted ? MutedVolumeIcon : VolumeIcon, $"{_viewModel.Volume:0}%");
    }

    private void ShowPlaybackFeedback(Geometry? icon, string? volume = null)
    {
        if (!_viewModel.IsMedia || _closing || WindowState == WindowState.Minimized) return;
        PlaybackFeedbackIcon.Data = icon;
        PlaybackFeedbackVolume.Text = volume;
        PlaybackFeedbackVolume.IsVisible = volume is not null;
        _playbackFeedbackTimer.Stop();
        if (PlaybackFeedbackPopup.Child is not null) PlaybackFeedbackPopup.IsOpen = true;
        else PlaybackFeedbackOverlay.IsVisible = true;
        _playbackFeedbackTimer.Start();
    }

    private void MovePlaybackFeedback(bool usePopup)
    {
        if (usePopup == (PlaybackFeedbackPopup.Child is not null)) return;
        HidePlaybackFeedback();
        if (usePopup)
        {
            PlaybackFeedbackOverlay.Child = null;
            PlaybackFeedbackPopup.Child = PlaybackFeedback;
        }
        else
        {
            PlaybackFeedbackPopup.Child = null;
            PlaybackFeedbackOverlay.Child = PlaybackFeedback;
        }
    }

    private void HidePlaybackFeedback()
    {
        _playbackFeedbackTimer.Stop();
        PlaybackFeedbackPopup.IsOpen = false;
        PlaybackFeedbackOverlay.IsVisible = false;
    }
}
