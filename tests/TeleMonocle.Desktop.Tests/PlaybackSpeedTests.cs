using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Xunit;

namespace TeleMonocle.Desktop.Tests;

public sealed class PlaybackSpeedTests
{
    [AvaloniaFact]
    public void DropdownOffersQuarterSpeedStepsAndDefaultsToNormalSpeed()
    {
        var window = new MainWindow();
        try
        {
            var dropdown = window.FindControl<ComboBox>("SpeedBox")!;
            Assert.Equal(new[] { .25f, .5f, .75f, 1f, 1.25f, 1.5f, 1.75f, 2f }, dropdown.Items.Cast<float>());
            Assert.Equal(1f, dropdown.SelectedItem);

            var label = Assert.IsType<TextBlock>(dropdown.ItemTemplate!.Build(1.75f));
            label.DataContext = 1.75f;
            Assert.Equal($"{1.75f:0.##}×", label.Text);
        }
        finally { window.Close(); }
    }

    [AvaloniaTheory]
    [InlineData(1.75f, null, 1.75f)]
    [InlineData(null, 3, 1.5f)]
    public void PlaybackRestartRestoresTheMultiplier(float? speed, int? legacyIndex, float expected)
    {
        var restart = new PlaybackRestartState(null, [], 0, 0, false, speed, null, null, false) { SpeedIndex = legacyIndex };
        var window = new MainWindow(restart);
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(expected, window.FindControl<ComboBox>("SpeedBox")!.SelectedItem);
        }
        finally { window.Close(); }
    }
}
