using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Xunit;

namespace TeleMonocle.Desktop.Tests;

public sealed class FullscreenChromeTests
{
    [AvaloniaFact]
    public void FullScreenMovesTheTitleBarOutOfTheLayoutAndBack()
    {
        var window = new MainWindow();
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            var layout = window.FindControl<Grid>("WindowLayout")!;
            var titleBar = window.FindControl<Border>("TitleBar")!;
            var popup = window.FindControl<Popup>("TitleBarPopup")!;

            window.WindowState = WindowState.FullScreen;
            Dispatcher.UIThread.RunJobs();
            Assert.DoesNotContain(titleBar, layout.Children);
            Assert.Same(titleBar, popup.Child);
            Assert.False(popup.IsOpen);
            Assert.Equal(window.ClientSize.Width, titleBar.Width);

            window.WindowState = WindowState.Normal;
            Dispatcher.UIThread.RunJobs();
            Assert.Same(titleBar, layout.Children[0]);
            Assert.Null(popup.Child);
            Assert.True(double.IsNaN(titleBar.Width));
            Assert.Null(titleBar.RenderTransform);
        }
        finally { window.Close(); }
    }
}
