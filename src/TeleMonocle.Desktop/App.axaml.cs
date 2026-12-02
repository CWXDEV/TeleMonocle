using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using TeleMonocle.Core;

namespace TeleMonocle.Desktop;

public sealed partial class App : Application
{
    public static AppBuilder BuildAvaloniaApp(bool lowMemory = false)
    {
        var builder = AppBuilder.Configure<App>().UsePlatformDetect();
        // UI rasterization avoids the Windows GPU-stack overhead; LibVLC renders video separately.
        if (lowMemory && OperatingSystem.IsWindows())
            builder.With(new Win32PlatformOptions { RenderingMode = [Win32RenderingMode.Software] });
        return builder;
    }

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var window = Program.RestartPlayback is { } restart ? new MainWindow(restart) : desktop.Args switch
            {
                ["--play-queue", .. var songs] => new MainWindow(null, songs.Where(IsAudio).ToArray()),
                ["--open-selection", .. var files] when files.Length > 1 && files.All(IsAudio) => new MainWindow(null, files),
                ["--open-selection", .. var files] => new MainWindow(null, initialSelection: files),
                _ => new MainWindow(desktop.Args?.FirstOrDefault(File.Exists))
            };
            var placementPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MediaViewer", "window.json");
            WindowPlacementPersistence.Attach(window, new WindowPlacementStore(placementPath));
            desktop.MainWindow = window;
        }
        base.OnFrameworkInitializationCompleted();
    }

    private static bool IsAudio(string path) => MediaFile.Classify(path) == MediaKind.Audio;
}
