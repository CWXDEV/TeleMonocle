using Avalonia;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using TeleMonocle.Desktop.Platforms;
using Microsoft.Win32;

namespace TeleMonocle.Desktop;

internal static class Program
{
    private static bool _lowMemory;
    internal static PlaybackRestartState? RestartPlayback { get; private set; }
    internal static bool LowMemory => _lowMemory;
    internal static string UpdateStatus { get; private set; } = "";
    [STAThread]
    public static int Main(string[] args)
    {
        _lowMemory = args.Contains("--low-memory");
        if (_lowMemory) args = args.Where(arg => arg != "--low-memory").ToArray();
        if (OperatingSystem.IsWindows() && args is ["--apply-portable-update", var applyParent] && int.TryParse(applyParent, out var applyPid))
            return PortableUpdater.ApplyAndRestart(applyPid, _lowMemory);
        if (OperatingSystem.IsWindows() && args is ["--finish-portable-update", var work, var finishParent] && int.TryParse(finishParent, out var finishPid))
        {
            UpdateStatus = PortableUpdater.Finish(work, finishPid);
            args = [];
        }
        FileStream? appLock = null;
        if (OperatingSystem.IsWindows() && !RuntimeFeature.IsDynamicCodeSupported && args is not ["--generate-plugin-cache"])
        {
            try { appLock = PortablePackage.OpenLock(AppContext.BaseDirectory, FileShare.ReadWrite); }
            catch (IOException error) when ((error.HResult & 0xFFFF) is 32 or 33) { return 1; }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
        }
        using var releaseLock = appLock;
        if (args is ["--resume-after-restart", var token, var parent] &&
            Guid.TryParseExact(token, "N", out var id) && int.TryParse(parent, out var parentId) &&
            PlaybackRestartState.Take(id) is { } state)
        {
            try
            {
                using var previous = Process.GetProcessById(parentId);
                if (!previous.WaitForExit(30_000)) return 1;
            }
            catch (ArgumentException) { } // The previous process already exited.
            RestartPlayback = state;
            args = [];
        }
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
        if (OperatingSystem.IsWindows() && VideoOpenRequests.SingleVideoPath(args) is { } video &&
            PlayerPreferencesPersistence.CurrentUserStore().Load().ReuseVideoWindow &&
            VideoOpenRequests.SendAsync(VideoOpenRequests.PipeName(), video).GetAwaiter().GetResult()) return 0;
        return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    internal static void Restart(PlaybackRestartState state)
    {
        var executable = Environment.ProcessPath ?? throw new InvalidOperationException("The TeleMonocle executable could not be found.");
        var start = new ProcessStartInfo(executable) { UseShellExecute = false };
        if (Path.GetFileNameWithoutExtension(executable).Equals("dotnet", StringComparison.OrdinalIgnoreCase))
            start.ArgumentList.Add(Path.GetFullPath(Environment.GetCommandLineArgs()[0]));
        if (_lowMemory) start.ArgumentList.Add("--low-memory");
        var id = Guid.NewGuid();
        start.ArgumentList.Add("--resume-after-restart");
        start.ArgumentList.Add(id.ToString("N"));
        start.ArgumentList.Add(Environment.ProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture));
        try
        {
            state.Write(id);
            using var next = Process.Start(start) ?? throw new InvalidOperationException("TeleMonocle could not start.");
        }
        catch
        {
            PlaybackRestartState.Delete(id);
            throw;
        }
    }

    public static AppBuilder BuildAvaloniaApp() => App.BuildAvaloniaApp(_lowMemory);
}
