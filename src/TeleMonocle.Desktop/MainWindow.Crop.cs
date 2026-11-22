using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using TeleMonocle.Core;
using TeleMonocle.Media;

namespace TeleMonocle.Desktop;

public sealed partial class MainWindow
{
    private int? _exportModeBeforeCrop;
    private MediaProbe? _cropSource;
    private VideoCrop? _crop;
    private CropDrag? _cropDrag;
    private Rect _cropViewport;
    private Size _cropFrameSize;
    private static readonly Cursor CropMoveCursor = new(StandardCursorType.SizeAll);
    private static readonly Cursor CropHorizontalCursor = new(StandardCursorType.SizeWestEast);
    private static readonly Cursor CropVerticalCursor = new(StandardCursorType.SizeNorthSouth);
    private static readonly Cursor CropDownDiagonalCursor = new(StandardCursorType.TopLeftCorner);
    private static readonly Cursor CropUpDiagonalCursor = new(StandardCursorType.TopRightCorner);
    private CancellationTokenSource? _cropProbeCancellation;
    private Task _cropProbeTask = Task.CompletedTask;

    private sealed record CropDrag(IPointer Pointer, Point Start, VideoCrop Crop, int Horizontal, int Vertical);

    private void WireCropOutline()
    {
        CropOutlinePopup.Opened += (_, _) =>
        {
            if (TopLevel.GetTopLevel(CropOutlineBox) is PopupRoot root)
            {
                root.Background = Brushes.Transparent;
                root.TransparencyLevelHint = [WindowTransparencyLevel.Transparent];
            }
            KeepVideoControlsAboveCrop();
        };
        VideoContainer.LayoutUpdated += (_, _) =>
        {
            if (!IsEditingCrop || _cropSource is null) return;
            var viewport = CropViewport();
            if (viewport == _cropViewport) return;
            EndCropDrag();
            UpdateCropOutline();
        };
        CropOutlineBox.PointerPressed += CropPointerPressed;
        CropOutlineBox.PointerMoved += CropPointerMoved;
        CropOutlineBox.PointerReleased += (_, e) =>
        {
            if (_cropDrag?.Pointer != e.Pointer || e.InitialPressMouseButton != MouseButton.Left) return;
            EndCropDrag();
        };
        CropOutlineBox.PointerCaptureLost += (_, _) => EndCropDrag();
        _viewModel.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(MainViewModel.ShowTrimTools) or nameof(MainViewModel.CropEnabled))
                UpdateCropOutline();
            if (e.PropertyName == nameof(MainViewModel.IsExporting))
            {
                EndCropDrag();
                UpdateCropOutline();
            }
        };
    }

    private bool IsEditingCrop => _viewModel.ShowTrimTools && _viewModel.CropEnabled;

    private void CropEnabledChanged(object? sender, RoutedEventArgs e)
    {
        if (!_initialized) return;
        if (CropCheckBox.IsChecked == true)
        {
            _exportModeBeforeCrop = TrimModeBox.SelectedIndex;
            TrimModeBox.SelectedIndex = 1;
            if (_cropSource is null && _cropProbeCancellation is null && _path is { } source && !_closing)
                _cropProbeTask = ReadCropSourceAsync(source);
        }
        else if (_exportModeBeforeCrop is { } mode)
        {
            TrimModeBox.SelectedIndex = mode;
            _exportModeBeforeCrop = null;
        }
    }

    private void ResetCrop()
    {
        _cropProbeCancellation?.Cancel();
        _cropSource = null;
        _crop = null;
        _viewModel.CropEnabled = false;
        CropHint.Text = "";
    }

    private VideoCrop? ReadCrop()
    {
        if (!_viewModel.CropEnabled) return null;
        return _crop ?? throw new InvalidOperationException("The crop box is unavailable until the video size is read.");
    }

    private async Task ReadCropSourceAsync(string source)
    {
        using var cancellation = new CancellationTokenSource();
        _cropProbeCancellation = cancellation;
        CropHint.Text = "Reading video size…";
        try
        {
            var probe = await new FFmpegExporter(MediaTools.Discover()).ProbeAsync(source, cancellation.Token);
            cancellation.Token.ThrowIfCancellationRequested();
            if (probe.VideoWidth <= 0 || probe.VideoHeight <= 0)
                throw new InvalidDataException("The source video dimensions could not be read.");
            _cropSource = probe;
            var x = probe.VideoWidth / 10;
            var y = probe.VideoHeight / 10;
            _crop = new VideoCrop(probe.VideoWidth - 2 * x, probe.VideoHeight - 2 * y, x, y);
            UpdateCropOutline();
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
        catch (Exception exception)
        {
            if (!cancellation.IsCancellationRequested)
            {
                CropHint.Text = "Video size unavailable";
                if (_viewModel.CropEnabled) _viewModel.Status = UserMessage(exception);
            }
        }
        finally { _cropProbeCancellation = null; }
    }

    private void UpdateCropOutline()
    {
        var viewport = CropViewport();
        if (_closing || WindowState == WindowState.Minimized || !IsEditingCrop || !_viewModel.IsVideo ||
            _cropSource is not { } source || _crop is null || viewport.Width <= 0 || viewport.Height <= 0)
        {
            EndCropDrag();
            CropOutlinePopup.IsOpen = false;
            PositionVideoControls();
            return;
        }

        var fullFrame = new VideoCrop(source.VideoWidth, source.VideoHeight, 0, 0);
        var frame = fullFrame.Project(source, viewport.Width, viewport.Height);
        _cropViewport = viewport;
        _cropFrameSize = new Size(frame.Width, frame.Height);
        CropOutlinePopup.PlacementRect = new Rect(viewport.X + frame.X, viewport.Y + frame.Y, frame.Width, frame.Height);
        CropOutlinePopup.Width = frame.Width;
        CropOutlinePopup.Height = frame.Height;
        CropOutlineBox.IsHitTestVisible = !_viewModel.IsExporting;
        UpdateCropBox(source, _crop);
        CropOutlinePopup.IsOpen = true;
        PositionVideoControls();
    }

    private Rect CropViewport() => new(VideoContainer.TranslatePoint(default, WindowLayout) ?? default, VideoContainer.Bounds.Size);

    private void UpdateCropBox(MediaProbe source, VideoCrop crop)
    {
        var (x, y) = crop.Origin!.Value;
        var scaleX = _cropFrameSize.Width / source.VideoWidth;
        var scaleY = _cropFrameSize.Height / source.VideoHeight;
        Canvas.SetLeft(CropOutlineBox, x * scaleX);
        Canvas.SetTop(CropOutlineBox, y * scaleY);
        CropOutlineBox.Width = crop.Width * scaleX;
        CropOutlineBox.Height = crop.Height * scaleY;
        CropHint.Text = $"Drag to move or resize  ·  {crop.Width} × {crop.Height} px";
    }

    private (int Horizontal, int Vertical) CropEdges(Point point)
    {
        static int Edge(double position, double length)
        {
            var grip = Math.Min(12, length / 3);
            return position < grip ? -1 : position >= length - grip ? 1 : 0;
        }

        return (Edge(point.X, CropOutlineBox.Bounds.Width), Edge(point.Y, CropOutlineBox.Bounds.Height));
    }

    private void CropPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (_cropDrag is not null || _crop is not { } crop || !e.GetCurrentPoint(CropOutlineBox).Properties.IsLeftButtonPressed) return;
        var (horizontal, vertical) = CropEdges(e.GetPosition(CropOutlineBox));
        _cropDrag = new CropDrag(e.Pointer, e.GetPosition(CropCanvas), crop, horizontal, vertical);
        e.Pointer.Capture(CropOutlineBox);
        e.Handled = true;
    }

    private void CropPointerMoved(object? sender, PointerEventArgs e)
    {
        if (_cropDrag is not { } drag)
        {
            CropOutlineBox.Cursor = CropEdges(e.GetPosition(CropOutlineBox)) switch
            {
                (0, 0) => CropMoveCursor,
                (_, 0) => CropHorizontalCursor,
                (0, _) => CropVerticalCursor,
                (-1, -1) or (1, 1) => CropDownDiagonalCursor,
                _ => CropUpDiagonalCursor
            };
            return;
        }

        if (drag.Pointer != e.Pointer || _cropSource is not { } source) return;
        var delta = e.GetPosition(CropCanvas) - drag.Start;
        var dx = (int)Math.Round(delta.X * source.VideoWidth / _cropFrameSize.Width);
        var dy = (int)Math.Round(delta.Y * source.VideoHeight / _cropFrameSize.Height);
        var (x, y) = drag.Crop.Origin!.Value;
        var width = drag.Crop.Width;
        var height = drag.Crop.Height;
        if (drag is { Horizontal: 0, Vertical: 0 })
        {
            x = Math.Clamp(x + dx, 0, source.VideoWidth - width);
            y = Math.Clamp(y + dy, 0, source.VideoHeight - height);
        }
        else
        {
            (x, width) = ResizeCropAxis(x, width, dx, drag.Horizontal, source.VideoWidth, _cropFrameSize.Width);
            (y, height) = ResizeCropAxis(y, height, dy, drag.Vertical, source.VideoHeight, _cropFrameSize.Height);
        }
        _crop = new VideoCrop(width, height, x, y);
        UpdateCropBox(source, _crop);
        e.Handled = true;
    }

    private static (int Start, int Length) ResizeCropAxis(int start, int length, int delta, int edge, int sourceLength, double displayedLength)
    {
        var end = start + length;
        var minimum = (int)Math.Clamp(Math.Ceiling(24 * sourceLength / displayedLength), 1, length);
        if (edge < 0) start = Math.Clamp(start + delta, 0, end - minimum);
        if (edge > 0) end = Math.Clamp(end + delta, start + minimum, sourceLength);
        return (start, end - start);
    }

    private void EndCropDrag()
    {
        if (_cropDrag is not { } drag) return;
        _cropDrag = null;
        if (drag.Pointer.Captured == CropOutlineBox) drag.Pointer.Capture(null);
        PositionVideoControls();
    }
}
