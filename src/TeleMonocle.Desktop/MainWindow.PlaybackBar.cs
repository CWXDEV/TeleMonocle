using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace TeleMonocle.Desktop;

public sealed partial class MainWindow
{
    private static readonly TimeSpan PlaybackBarIdle = TimeSpan.FromSeconds(4);
    private static readonly TimeSpan PlaybackRefreshInterval = TimeSpan.FromMilliseconds(33);
    private static readonly TimeSpan HiddenPlaybackRefreshInterval = TimeSpan.FromMilliseconds(200);
    private const double PlaybackOverlayMargin = 16;
    private long _playbackActivity;
    private PixelPoint? _lastCursor;
    private bool _keyboardOnPlaybackBar;
    private bool _playbackBarVisible = true;
    private readonly DispatcherTimer _closeVideoPopup = new() { Interval = TimeSpan.FromMilliseconds(200) };

    private void WirePlaybackBar()
    {
        _closeVideoPopup.Tick += (_, _) =>
        {
            _closeVideoPopup.Stop();
            SyncVideoControlsPopup();
        };
        VideoContainer.SizeChanged += (_, _) => SizeVideoControls();
        PlaybackBar.SizeChanged += (_, _) => PositionVideoControls();
        VideoControlsPopup.Opened += (_, _) => KeepVideoControlsAboveCrop();
        PlaybackBar.DataContext = _viewModel;
        AddHandler(PointerMovedEvent, PlaybackPointerMoved, RoutingStrategies.Tunnel, handledEventsToo: true);
        AddHandler(KeyDownEvent, (_, _) =>
        {
            if (!_viewModel.IsVideo) return;
            _keyboardOnPlaybackBar = PlaybackBar.IsKeyboardFocusWithin;
            ShowPlaybackBar();
        }, RoutingStrategies.Tunnel, handledEventsToo: true);
        PlaybackBar.GotFocus += (_, e) =>
        {
            _keyboardOnPlaybackBar = e.NavigationMethod != NavigationMethod.Pointer;
            ShowPlaybackBar();
        };
    }

    private void PlaybackPointerMoved(object? sender, PointerEventArgs e)
    {
        if (!_viewModel.IsVideo) return;
        // Windows sends a mouse move without movement when a window under the pointer appears or disappears,
        // such as the controls popup closing. Only a real change of position counts as activity.
        if (e.Source is Visual source && !PointerActuallyMoved(source.PointToScreen(e.GetPosition(source)))) return;
        _keyboardOnPlaybackBar = false;
        ShowPlaybackBar();
    }

    private bool PointerActuallyMoved(PixelPoint position)
    {
        if (_lastCursor == position) return false;
        _lastCursor = position;
        return true;
    }

    private void UpdateVideoControlsPlacement()
    {
        var hasVideoSurface = !_closing && _videoView is not null;
        MovePlaybackBar(overlay: OperatingSystem.IsWindows() && hasVideoSurface);
        MovePlaybackFeedback(usePopup: hasVideoSurface);
    }

    private void ShowPlaybackBar()
    {
        _playbackActivity = Stopwatch.GetTimestamp();
        SetPlaybackBarVisible(true);
    }

    private void SetPlaybackBarVisible(bool visible)
    {
        if (visible == _playbackBarVisible) return;
        _playbackBarVisible = visible;
        _playbackTimer.Interval = visible ? PlaybackRefreshInterval : HiddenPlaybackRefreshInterval;
        PlaybackBar.Opacity = visible ? 1 : 0;
        PlaybackBar.IsHitTestVisible = visible;
        if (visible)
        {
            _closeVideoPopup.Stop();
            SyncVideoControlsPopup();
        }
        else if (VideoControlsPopup.IsOpen) _closeVideoPopup.Start();
    }

    private void MovePlaybackBar(bool overlay)
    {
        if (overlay == (VideoControlsPopup.Child is not null)) return;
        if (overlay)
        {
            PlaybackDock.Child = null;
            PlaybackDock.Padding = default;
            VideoControlsPopup.Child = PlaybackBar;
            SizeVideoControls();
        }
        else
        {
            _closeVideoPopup.Stop();
            VideoControlsPopup.IsOpen = false;
            VideoControlsPopup.Child = null;
            PlaybackBar.ClearValue(WidthProperty);
            PlaybackDock.Child = PlaybackBar;
            PlaybackDock.Padding = new Thickness(16, 0, 16, 12);
        }
    }

    private void SizeVideoControls()
    {
        if (VideoControlsPopup.Child is null || VideoContainer.Bounds.Width <= 0) return;
        PlaybackBar.Width = Math.Clamp(VideoContainer.Bounds.Width - 2 * PlaybackOverlayMargin, 1, 850);
        PositionVideoControls();
        SyncVideoControlsPopup();
    }

    private void PositionVideoControls()
    {
        if (VideoControlsPopup.Child is null || _cropDrag is not null) return;
        var viewport = VideoContainer.Bounds.Size;
        var height = PlaybackBar.Bounds.Height;
        var bottom = Math.Max(0, viewport.Height - height - PlaybackOverlayMargin);
        var top = bottom;

        if (CropOutlinePopup.IsOpen && CropOutlinePopup.PlacementRect is { } frame && height > 0)
        {
            var left = frame.X - _cropViewport.X + Canvas.GetLeft(CropOutlineBox);
            var barLeft = (viewport.Width - PlaybackBar.Width) / 2;
            if (left < viewport.Width - barLeft && left + CropOutlineBox.Width > barLeft)
            {
                var cropTop = frame.Y - _cropViewport.Y + Canvas.GetTop(CropOutlineBox);
                var cropBottom = cropTop + CropOutlineBox.Height;
                var clearance = Math.Min(12, CropOutlineBox.Height / 3);
                bool CoversEdge(double y) =>
                    (y < cropTop + clearance && y + height > cropTop) ||
                    (y < cropBottom && y + height > cropBottom - clearance);

                if (CoversEdge(bottom))
                {
                    top = Math.Min(PlaybackOverlayMargin, bottom);
                    if (CoversEdge(top)) top = (viewport.Height - height) / 2;
                }
            }
        }

        VideoControlsPopup.VerticalOffset = top + height - viewport.Height;
    }

    private void KeepVideoControlsAboveCrop()
    {
        if (!OperatingSystem.IsWindows() || !CropOutlinePopup.IsOpen ||
            TopLevel.GetTopLevel(CropOutlineBox)?.TryGetPlatformHandle() is not { Handle: var outline } ||
            TopLevel.GetTopLevel(PlaybackBar)?.TryGetPlatformHandle() is not { Handle: var controls }) return;

        const uint KeepPositionAndSize = 0x0002 | 0x0001;
        const uint NoActivateOrOwnerReorder = 0x0010 | 0x0200;
        SetWindowPos(outline, controls, 0, 0, 0, 0, KeepPositionAndSize | NoActivateOrOwnerReorder);
    }

    private void SyncVideoControlsPopup()
    {
        VideoControlsPopup.IsOpen = VideoControlsPopup.Child is not null && !_closing &&
            WindowState != WindowState.Minimized && VideoContainer.Bounds.Width > 0 &&
            (_playbackBarVisible || _closeVideoPopup.IsEnabled);
    }

    private void StartPlaybackUpdates()
    {
        _playbackClock.Reset();
        ShowPlaybackBar();
        SyncVideoControlsPopup();
        _playbackTimer.Start();
    }

    private void StopPlaybackUpdates()
    {
        _playbackTimer.Stop();
        ShowPlaybackBar();
        SyncVideoControlsPopup();
    }

    private void UpdatePlaybackBar(bool playing)
    {
        // Native overlays can keep pointer moves from reaching the main window.
        if (OperatingSystem.IsWindows() && GetCursorPos(out var cursor))
        {
            if (PointerActuallyMoved(new PixelPoint(cursor.X, cursor.Y)) && TryGetPlatformHandle() is { Handle: var owner })
            {
                var hovered = WindowFromPoint(cursor);
                if (hovered == owner || IsChild(owner, hovered))
                {
                    _keyboardOnPlaybackBar = false;
                    ShowPlaybackBar();
                }
            }
        }

        if (!playing || _viewModel.ShowTrimTools || _viewModel.IsExporting || (_playbackBarVisible && PlaybackBar.IsPointerOver) ||
            SpeedBox.IsDropDownOpen || AudioTrackButton.Flyout?.IsOpen == true || SubtitleTrackButton.Flyout?.IsOpen == true ||
            (_keyboardOnPlaybackBar && PlaybackBar.IsKeyboardFocusWithin))
        {
            ShowPlaybackBar();
        }
        else if (Stopwatch.GetElapsedTime(_playbackActivity) >= PlaybackBarIdle)
        {
            SetPlaybackBarVisible(false);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct CursorPoint { public int X; public int Y; }

    [DllImport("user32.dll", ExactSpelling = true)] private static extern bool GetCursorPos(out CursorPoint point);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern nint WindowFromPoint(CursorPoint point);
    [DllImport("user32.dll", ExactSpelling = true)] private static extern bool IsChild(nint parent, nint window);
    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern bool SetWindowPos(nint window, nint insertAfter, int x, int y, int width, int height, uint flags);
}
