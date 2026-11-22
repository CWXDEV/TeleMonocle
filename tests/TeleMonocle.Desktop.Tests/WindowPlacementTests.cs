using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using TeleMonocle.Core;
using Xunit;

namespace TeleMonocle.Desktop.Tests;

public sealed class WindowPlacementTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "TeleMonocle.WindowTests", Guid.NewGuid().ToString("N"));
    private WindowPlacementStore Store => new(Path.Combine(_directory, "window.json"));

    [AvaloniaFact]
    public async Task TwoWindowsRemainIndependentAndLastClosedPlacementWins()
    {
        var first = CreateWindow();
        var second = CreateWindow();
        try
        {
            first.Show();
            second.Show();
            first.Position = new PixelPoint(30, 40);
            first.Width = 960;
            first.Height = 650;
            second.Position = new PixelPoint(80, 90);
            second.Width = 1000;
            second.Height = 700;
            await FlushGeometryAsync();
            first.Close();
            Assert.True(second.IsVisible);
            Assert.Equal(new WindowPlacement(960, 650, 30, 40), Store.Load());
            second.Close();
            Assert.Equal(new WindowPlacement(1000, 700, 80, 90), Store.Load());
            var reopened = CreateWindow();
            try
            {
                reopened.Show();
                await FlushGeometryAsync();
                Assert.Equal(1000, reopened.ClientSize.Width);
                Assert.Equal(700, reopened.ClientSize.Height);
                Assert.Equal(new PixelPoint(80, 90), reopened.Position);
            }
            finally { reopened.Close(); }
        }
        finally { first.Close(); second.Close(); }
    }

    [AvaloniaTheory]
    [InlineData(WindowState.Maximized, true)]
    [InlineData(WindowState.Minimized, false)]
    [InlineData(WindowState.FullScreen, false)]
    public async Task SpecialWindowStatesDoNotOverwriteTheNormalBounds(WindowState state, bool maximized)
    {
        var window = CreateWindow();
        try
        {
            window.Show();
            window.Position = new PixelPoint(20, 30);
            window.Width = 980;
            window.Height = 660;
            await FlushGeometryAsync();
            window.WindowState = state;
            window.Width = 1600;
            window.Height = 900;
            await FlushGeometryAsync();
            window.Close();
            Assert.Equal(new WindowPlacement(980, 660, 20, 30, maximized), Store.Load());
        }
        finally { window.Close(); }
    }

    private Window CreateWindow()
    {
        var window = new Window { Width = 1180, Height = 800, MinWidth = 900, MinHeight = 600 };
        WindowPlacementPersistence.Attach(window, Store);
        return window;
    }

    [AvaloniaFact]
    public async Task MaximizedWindowRestoresItsStateAndNormalBounds()
    {
        var expected = new WindowPlacement(980, 660, 40, 60, true);
        Assert.True(Store.Save(expected));
        var window = CreateWindow();
        try
        {
            window.Show();
            await FlushGeometryAsync();
            Assert.Equal(WindowState.Maximized, window.WindowState);
            window.Close();
            Assert.Equal(expected, Store.Load());
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task CancelledCloseDoesNotPersistAnUnclosedWindow()
    {
        var window = CreateWindow();
        EventHandler<WindowClosingEventArgs> cancel = (_, args) => args.Cancel = true;
        try
        {
            window.Show();
            window.Closing += cancel;
            await FlushGeometryAsync();
            window.Close();
            Assert.True(window.IsVisible);
            Assert.Null(Store.Load());
        }
        finally { window.Closing -= cancel; window.Close(); }
    }

    private static async Task FlushGeometryAsync() => await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);

    public void Dispose()
    {
        if (Directory.Exists(_directory)) Directory.Delete(_directory, recursive: true);
    }
}
