using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;

namespace TeleMonocle.Desktop;

internal sealed class PlaybackPositionSlider : Slider
{
    private (long Start, long End)? _trimBounds;

    static PlaybackPositionSlider()
    {
        ValueProperty.OverrideMetadata<PlaybackPositionSlider>(new StyledPropertyMetadata<double>(
            coerce: (owner, value) => ((PlaybackPositionSlider)owner).ClampValue(value)));
    }

    protected override Type StyleKeyOverride => typeof(Slider);

    public bool IsScrubbing => IsDragging;

    public void SetTrimBounds((long Start, long End)? bounds)
    {
        if (_trimBounds == bounds) return;
        var position = Value;
        _trimBounds = bounds;
        SetCurrentValue(ValueProperty, position);
        CoerceValue(ValueProperty);
    }

    private double ClampValue(double value) => _trimBounds is { } bounds
        ? Math.Clamp(value, bounds.Start, bounds.End)
        : Math.Clamp(value, Minimum, Maximum);

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (e.Handled || Track is not { Thumb: { } thumb } track ||
            track.Bounds.Width <= thumb.Bounds.Width || !e.GetCurrentPoint(track).Properties.IsLeftButtonPressed) return;

        SetCurrentValue(ValueProperty, track.ValueFromPoint(e.GetPosition(track)));
        e.Handled = true;
    }
}
