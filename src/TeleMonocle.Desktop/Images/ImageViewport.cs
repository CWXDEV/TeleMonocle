using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;

namespace TeleMonocle.Desktop.Images;

public sealed class ImageViewport : Control
{
    private Bitmap? _bitmap;
    private double _zoom = 1;
    private Vector _pan;
    private Point? _dragPoint;

    public ImageViewport() { ClipToBounds = true; Focusable = true; }

    public Bitmap? Bitmap
    {
        get => _bitmap;
        set { _bitmap = value; Fit(); }
    }

    private double FitScale => _bitmap is null ? 1 : Math.Min(Bounds.Width / _bitmap.PixelSize.Width, Bounds.Height / _bitmap.PixelSize.Height);
    public void Fit() { _zoom = 1; _pan = default; InvalidateVisual(); }
    public void ActualSize() { if (FitScale > 0) _zoom = 1 / FitScale; _pan = default; InvalidateVisual(); }
    public void Zoom(double factor) { _zoom = Math.Clamp(_zoom * factor, .05, 64); InvalidateVisual(); }

    public override void Render(DrawingContext context)
    {
        context.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size));
        if (_bitmap is null) return;
        var size = new Size(_bitmap.PixelSize.Width * FitScale * _zoom, _bitmap.PixelSize.Height * FitScale * _zoom);
        var origin = new Point((Bounds.Width - size.Width) / 2 + _pan.X, (Bounds.Height - size.Height) / 2 + _pan.Y);
        context.DrawImage(_bitmap, new Rect(0, 0, _bitmap.Size.Width, _bitmap.Size.Height), new Rect(origin, size));
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        var point = e.GetPosition(this);
        var oldZoom = _zoom;
        Zoom(e.Delta.Y > 0 ? 1.2 : 1 / 1.2);
        var offset = point - new Point(Bounds.Width / 2, Bounds.Height / 2);
        _pan = offset - (offset - _pan) * (_zoom / oldZoom);
        InvalidateVisual();
        e.Handled = true;
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            _dragPoint = e.GetPosition(this);
            e.Pointer.Capture(this);
            Focus();
        }
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        if (_dragPoint is not { } previous) return;
        var point = e.GetPosition(this);
        _pan += point - previous;
        _dragPoint = point;
        InvalidateVisual();
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e) { _dragPoint = null; e.Pointer.Capture(null); }
    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e) => _dragPoint = null;
    protected override void OnSizeChanged(SizeChangedEventArgs e) { base.OnSizeChanged(e); InvalidateVisual(); }
}
