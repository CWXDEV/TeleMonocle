using Avalonia;
using TeleMonocle.Desktop.Platforms;
using Microsoft.Win32;

namespace TeleMonocle.Desktop;

internal static class Program
{
    private static bool _lowMemory;
    [STAThread]
    public static int Main(string[] args)
    {
        _lowMemory = args.Contains("--low-memory");
        if (_lowMemory) args = args.Where(arg => arg != "--low-memory").ToArray();
        TeleMonocle.Core.StartupDiagnostics.Write("Application starting");
        if (OperatingSystem.IsWindows() && args is ["--explorer-open", ..])
        {
            var files = ExplorerOpen.ReceiveSelection();
            if (files.Length == 0) return 1;
            args = ["--open-selection", .. files];
        }
        if (args is ["--generate-plugin-cache"])
        {
            try
            {
                TeleMonocle.Media.NativePlaybackEngine.GeneratePluginCache();
                return 0;
            }
            catch (Exception exception)
            {
                Console.Error.WriteLine(exception.Message);
                return 1;
            }
        }
        if (args is ["--register-open-with"] or ["--unregister-open-with"])
        {
            if (!OperatingSystem.IsWindows()) return 1;
            try
            {
                var associations = new WindowsFileAssociations(Registry.CurrentUser);
                var executable = Environment.ProcessPath!;
                if (args[0] == "--register-open-with") associations.Register(executable);
                else if (!associations.Unregister(executable)) return 2;
                WindowsFileAssociations.NotifyShell();
                return 0;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException or System.Security.SecurityException)
            {
                Console.Error.WriteLine(exception.Message);
                return 1;
            }
        }
        return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }
    public static AppBuilder BuildAvaloniaApp() => App.BuildAvaloniaApp(_lowMemory);
}
