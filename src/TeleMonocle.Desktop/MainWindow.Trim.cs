using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using TeleMonocle.Core;

namespace TeleMonocle.Desktop;

public sealed partial class MainWindow
{
    private long _trimStart;
    private long? _trimEnd;
    private TrimDrag? _trimDrag;

    private readonly record struct TrimDrag(IPointer Pointer, Border Handle, double Offset);

    private long TrimLength => (long)_duration.TotalMilliseconds;
    private long TrimEnd => _trimEnd ?? TrimLength;
    private (long Start, long End)? PlaybackTrimBounds => _viewModel.IsEditingVideo && TrimLength > 0
        ? (_trimStart, TrimEnd)
        : null;
    private double TrimTrackWidth => Math.Max(0, TrimTimeline.Bounds.Width - TrimStartHandle.Width - TrimEndHandle.Width);

    private void WireTrimTimeline()
    {
        _viewModel.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != nameof(MainViewModel.IsEditingVideo)) return;
            var playhead = (long)PositionSlider.Value;
            if (_viewModel.IsEditingVideo && playhead > 0 && playhead < TrimLength)
            {
                if (playhead >= TrimEnd) _trimEnd = null;
                _trimStart = playhead;
                UpdateTrimTimeline();
            }
            ApplyPlaybackTrimBounds();
        };
        TrimTimeline.SizeChanged += (_, _) => UpdateTrimTimeline();
        foreach (var handle in new[] { TrimStartHandle, TrimEndHandle })
        {
            handle.PointerPressed += TrimPointerPressed;
            handle.PointerMoved += TrimPointerMoved;
            handle.PointerReleased += TrimPointerReleased;
            handle.PointerCaptureLost += (_, _) => _trimDrag = null;
            handle.KeyDown += TrimHandleKeyDown;
        }
        UpdateTrimTimeline();
    }

    private void ResetTrim()
    {
        _trimDrag?.Pointer.Capture(null);
        _trimDrag = null;
        _trimStart = 0;
        _trimEnd = null;
        PositionSlider.SetTrimBounds(null);
        UpdateTrimTimeline();
    }

    private void UpdateTrimDuration()
    {
        if (_trimEnd >= TrimLength) _trimEnd = null;
        _trimStart = Math.Min(_trimStart, TrimEnd - 1);
        ApplyPlaybackTrimBounds();
        UpdateTrimTimeline();
    }

    private void ApplyPlaybackTrimBounds()
    {
        var previous = PositionSlider.Value;
        PositionSlider.SetTrimBounds(PlaybackTrimBounds);
        if (PositionSlider.Value != previous) SeekTo((long)PositionSlider.Value);
    }

    private void UpdateTrimTimeline()
    {
        var length = Math.Max(1, TrimLength);
        var width = TrimTrackWidth;
        var start = width * _trimStart / length;
        var end = width * TrimEnd / length;
        Canvas.SetLeft(TrimStartHandle, start);
        Canvas.SetLeft(TrimEndHandle, TrimStartHandle.Width + end);
        Canvas.SetLeft(TrimSelection, TrimStartHandle.Width + start);
        TrimSelection.Width = end - start;
        DescribeTrimHandle(TrimStartHandle, "Trim start", _trimStart);
        DescribeTrimHandle(TrimEndHandle, "Trim end", TrimEnd);
    }

    private static void DescribeTrimHandle(Border handle, string label, long milliseconds)
    {
        var description = $"{label} {MediaTime.Format(TimeSpan.FromMilliseconds(milliseconds))}";
        ToolTip.SetTip(handle, description);
        AutomationProperties.SetName(handle, description);
    }

    private void TrimPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (_trimDrag is not null || TrimLength <= 0 || TrimTrackWidth <= 0 || sender is not Border handle ||
            !e.GetCurrentPoint(handle).Properties.IsLeftButtonPressed) return;

        if (_viewModel.IsPlaying) Pause();
        handle.Focus(NavigationMethod.Pointer);
        var marker = Canvas.GetLeft(handle) + (handle == TrimStartHandle ? handle.Width : 0);
        _trimDrag = new TrimDrag(e.Pointer, handle, e.GetPosition(TrimTimeline).X - marker);
        e.Pointer.Capture(handle);
        e.Handled = true;
    }

    private void TrimPointerMoved(object? sender, PointerEventArgs e)
    {
        if (_trimDrag is not { } drag || drag.Pointer != e.Pointer || TrimTrackWidth <= 0 || TrimLength <= 0) return;
        var offset = e.GetPosition(TrimTimeline).X - drag.Offset - TrimStartHandle.Width;
        SetTrimHandle(drag.Handle, (long)Math.Round(Math.Clamp(offset / TrimTrackWidth, 0, 1) * TrimLength));
        e.Handled = true;
    }

    private void TrimPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (_trimDrag?.Pointer != e.Pointer || e.InitialPressMouseButton != MouseButton.Left) return;
        TrimPointerMoved(sender, e);
        _trimDrag = null;
        e.Pointer.Capture(null);
        if (_seekTimer.IsEnabled) SeekTo((long)PositionSlider.Value);
        e.Handled = true;
    }

    private void TrimHandleKeyDown(object? sender, KeyEventArgs e)
    {
        if (TrimLength <= 0 || sender is not Border handle) return;
        var current = handle == TrimStartHandle ? _trimStart : TrimEnd;
        var step = e.KeyModifiers.HasFlag(KeyModifiers.Shift) ? 1000 : 100;
        var position = e.Key switch
        {
            Key.Left => current - step,
            Key.Right => current + step,
            Key.Home => 0,
            Key.End => TrimLength,
            _ => current
        };
        if (e.Key is not (Key.Left or Key.Right or Key.Home or Key.End)) return;
        if (_viewModel.IsPlaying) Pause();
        SetTrimHandle(handle, position);
        e.Handled = true;
    }

    private void SetTrimHandle(Border handle, long position)
    {
        if (handle == TrimStartHandle)
        {
            position = Math.Clamp(position, 0, TrimEnd - 1);
            if (position == _trimStart) return;
            _trimStart = position;
        }
        else
        {
            position = Math.Clamp(position, _trimStart + 1, TrimLength);
            if (position == TrimEnd) return;
            _trimEnd = position == TrimLength ? null : position;
        }
        UpdateTrimTimeline();
        PositionSlider.SetTrimBounds(PlaybackTrimBounds);
        PositionSlider.Value = position;
    }

    private TrimRange ReadTrimRange()
    {
        if (TrimLength <= 0) throw new InvalidOperationException("The video duration is unavailable.");
        var range = new TrimRange(TimeSpan.FromMilliseconds(_trimStart), TimeSpan.FromMilliseconds(TrimEnd));
        range.Validate(_duration);
        return range;
    }
}
