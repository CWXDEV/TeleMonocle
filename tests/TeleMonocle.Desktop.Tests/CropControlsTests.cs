using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Xunit;

namespace TeleMonocle.Desktop.Tests;

public sealed class CropControlsTests
{
    [AvaloniaFact]
    public void EnablingCropSelectsAccurateExportAndDisablingItRestoresThePreviousMode()
    {
        var window = new MainWindow();
        try
        {
            var model = Assert.IsType<MainViewModel>(window.DataContext);
            model.IsVideo = model.ShowTrimTools = true;
            var crop = window.FindControl<CheckBox>("CropCheckBox")!;
            var mode = window.FindControl<ComboBox>("TrimModeBox")!;

            crop.SetCurrentValue(CheckBox.IsCheckedProperty, true);
            Assert.True(model.CropEnabled);
            Assert.Equal(1, mode.SelectedIndex);
            Assert.False(mode.IsEnabled);

            crop.SetCurrentValue(CheckBox.IsCheckedProperty, false);
            Assert.False(model.CropEnabled);
            Assert.Equal(0, mode.SelectedIndex);
            Assert.True(mode.IsEnabled);
        }
        finally { window.Close(); }
    }
}
