using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Xunit;

namespace TeleMonocle.Desktop.Tests;

public sealed class TrimControlsTests
{
    [AvaloniaTheory]
    [InlineData(4250, "00:00:04.250", "00:00:07.000")]
    [InlineData(8000, "00:00:08.000", "00:00:10.000")]
    [InlineData(0, "00:00:00.000", "00:00:07.000")]
    public void EnteringEditSeedsTrimStartFromTheCurrentPlayhead(long playhead, string start, string end)
    {
        var window = new MainWindow();
        try
        {
            var model = Assert.IsType<MainViewModel>(window.DataContext);
            var slider = window.FindControl<Slider>("PositionSlider")!;
            var startHandle = window.FindControl<Border>("TrimStartHandle")!;
            var endHandle = window.FindControl<Border>("TrimEndHandle")!;
            model.IsVideo = true;
            window.UpdatePlaybackDuration(10_000);
            model.ShowTrimTools = true;
            for (var step = 0; step < 3; step++)
                endHandle.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Left, KeyModifiers = KeyModifiers.Shift });

            model.ShowTrimTools = false;
            slider.Value = playhead;
            model.ShowTrimTools = true;

            Assert.Equal(playhead, slider.Value);
            Assert.Equal($"Trim start {start}", AutomationProperties.GetName(startHandle));
            Assert.Equal($"Trim end {end}", AutomationProperties.GetName(endHandle));
        }
        finally { window.Close(); }
    }
}
