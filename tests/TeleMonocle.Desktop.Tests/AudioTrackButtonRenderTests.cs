using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;

using Xunit;

namespace TeleMonocle.Desktop.Tests;

/// <summary>
/// Renders the playback bar off-screen with the app's real theme. Set TELEMONOCLE_SCREENSHOT_DIR to keep the PNGs.
/// </summary>
public sealed class AudioTrackButtonRenderTests
{
    [AvaloniaFact]
    public void AudioButtonHasAVisibleSurfaceThatReactsToHoverAndOpening()
    {
        // Controls.axaml resolves its StaticResources while loading, so the tokens must be app-wide for this test.
        var tokens = new ResourceInclude(new Uri("avares://TeleMonocle/")) { Source = new Uri("avares://TeleMonocle/Themes/Tokens.axaml") };
        Application.Current!.Resources.MergedDictionaries.Add(tokens);
        var window = ThemedWindow();
        try
        {
            var model = Assert.IsType<MainViewModel>(window.DataContext);
            model.IsEmpty = false;
            model.IsMedia = true;
            window.ShowAudioTracks(["Track 1 · Game", "Track 2 · Mic (English)"]);
            var subtitles = window.FindControl<Button>("SubtitleTrackButton")!;
            subtitles.IsVisible = true;
            window.Show();
            Dispatcher.UIThread.RunJobs();

            var bar = window.FindControl<Border>("PlaybackBar")!;
            var button = window.FindControl<Button>("AudioTrackButton")!;
            Assert.True(button.Bounds.Width > 0);

            var normal = Render(bar, "audio-button.png");
            var barColor = Pixel(normal, bar, new Point(4, bar.Bounds.Height / 2));
            var surface = Pixel(normal, bar, Inside(button, bar, 3));
            Assert.True(Distance(barColor, surface) > 8, $"Button surface {surface} blends into the bar {barColor}.");

            var center = button.TranslatePoint(new Point(button.Bounds.Width / 2, button.Bounds.Height / 2), window)!.Value;
            window.MouseMove(center, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();
            var hover = Render(bar, "audio-button-hover.png");
            Assert.True(Distance(surface, Pixel(hover, bar, Inside(button, bar, 3))) > 2, "Hover does not change the button.");

            window.MouseMove(new Point(1, 1), RawInputModifiers.None);
            // Headless has no popup windows, so set the state the open flyout gives its button.
            ((Avalonia.Controls.IPseudoClasses)button.Classes).Set(":flyout-open", true);
            Dispatcher.UIThread.RunJobs();
            Assert.Contains(":flyout-open", button.Classes);
            var open = Render(bar, "audio-button-open.png");
            var accent = Pixel(open, bar, Inside(button, bar, 3));
            Assert.True(Distance(surface, accent) > 8, "The open state is not distinct.");
        }
        finally
        {
            window.Close();
            Application.Current.Resources.MergedDictionaries.Remove(tokens);
        }
    }

    private static MainWindow ThemedWindow()
    {
        var window = new MainWindow { RequestedThemeVariant = ThemeVariant.Dark, Width = 900, Height = 560 };
        var baseUri = new Uri("avares://TeleMonocle/");
        window.Styles.Insert(0, new FluentTheme());
        window.Styles.Insert(1, new StyleInclude(baseUri) { Source = new Uri("avares://TeleMonocle/Themes/Controls.axaml") });
        return window;
    }

    private static Point Inside(Control control, Visual relativeTo, double inset) =>
        control.TranslatePoint(new Point(inset + 2, control.Bounds.Height / 2), relativeTo)!.Value;

    private const double Scale = 2;

    private static RenderTargetBitmap Render(Visual visual, string name)
    {
        var size = visual.Bounds.Size;
        var bitmap = new RenderTargetBitmap(new PixelSize((int)Math.Ceiling(size.Width * Scale), (int)Math.Ceiling(size.Height * Scale)),
            new Vector(96 * Scale, 96 * Scale));
        bitmap.Render(visual);
        if (Environment.GetEnvironmentVariable("TELEMONOCLE_SCREENSHOT_DIR") is { Length: > 0 } directory)
        {
            Directory.CreateDirectory(directory);
            using var file = File.Create(Path.Combine(directory, name));
            bitmap.Save(file, new PngBitmapEncoderOptions());
        }
        return bitmap;
    }

    private static Color Pixel(RenderTargetBitmap bitmap, Visual visual, Point point)
    {
        var x = (int)(point.X * Scale);
        var y = (int)(point.Y * Scale);
        // Reads one BGRA pixel; the bitmap uses the platform's 32-bit format.
        var bytes = new byte[4];
        var handle = System.Runtime.InteropServices.GCHandle.Alloc(bytes, System.Runtime.InteropServices.GCHandleType.Pinned);
        try { bitmap.CopyPixels(new PixelRect(x, y, 1, 1), handle.AddrOfPinnedObject(), 4, 4); }
        finally { handle.Free(); }
        return Color.FromArgb(bytes[3], bytes[2], bytes[1], bytes[0]);
    }

    private static double Distance(Color a, Color b) =>
        Math.Abs(a.R - b.R) + Math.Abs(a.G - b.G) + Math.Abs(a.B - b.B);
}
