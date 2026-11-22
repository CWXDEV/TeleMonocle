using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Threading;
using LibVLCSharp.Shared;
using TeleMonocle.Desktop;
using TeleMonocle.Media;

internal static class Program
{
    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    // Exercise the production open/close pipeline without adding diagnostic commands to the viewer.
    private static readonly MethodInfo OpenMethod = typeof(MainWindow).GetMethod("RequestOpenAsync", Private)!;
    private static readonly FieldInfo PlaybackField = typeof(MainWindow).GetField("_playback", Private)!;
    private static readonly FieldInfo MediaField = typeof(NativePlayback).GetField("_media", Private)!;
    private static readonly List<object> Checks = [];
    private static readonly List<Snapshot> Samples = [];
    private static readonly List<double> OpenMilliseconds = [];
    private static readonly List<double> HeartbeatMilliseconds = [];
    private static string[] _paths = [];
    private static string _report = "";
    private static int _switches;
    private static int _completed;
    private static bool _lowMemory;
    private static string _phase = "startup";

    [STAThread]
    public static int Main(string[] args)
    {
        if (!OperatingSystem.IsWindows() || args.Length is not (6 or 7) ||
            (args.Length == 7 && args[6] != "--low-memory") ||
            !int.TryParse(args[0], out _switches) || _switches < 20 || _switches % 20 != 0)
            throw new ArgumentException("Usage (Windows): TeleMonocle.Soak <switches, multiple of 20> <report.json> <video> <audio> <image> <second image> [--low-memory]");
        _report = Path.GetFullPath(args[1]);
        _lowMemory = args.Length == 7;
        _paths = args[2..6].Select(Path.GetFullPath).ToArray();
        foreach (var path in _paths) if (!File.Exists(path)) throw new FileNotFoundException(path);
        return App.BuildAvaloniaApp(_lowMemory)
            .AfterSetup(_ => Dispatcher.UIThread.Post(Run, DispatcherPriority.Background))
            .StartWithClassicDesktopLifetime([]);
    }

    private static Task Open(MainWindow window, string path) => (Task)OpenMethod.Invoke(window, [path, null, null])!;
    private static NativePlayback? Playback(MainWindow window) => (NativePlayback?)PlaybackField.GetValue(window);
    private static MainViewModel Model(MainWindow window) => (MainViewModel)window.DataContext!;

    private static async void Run()
    {
        var lifetime = (IClassicDesktopStyleApplicationLifetime)Application.Current!.ApplicationLifetime!;
        lifetime.ShutdownMode = ShutdownMode.OnExplicitShutdown;
        var window = (MainWindow)lifetime.MainWindow!;
        var clock = Stopwatch.StartNew();
        var heartbeat = Stopwatch.StartNew();
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(50) };
        timer.Tick += (_, _) =>
        {
            if (_phase == "switches") HeartbeatMilliseconds.Add(heartbeat.Elapsed.TotalMilliseconds);
            heartbeat.Restart();
        };
        timer.Start();
        var failures = new List<string>();
        object? idle = null;
        string[] modules = [];
        var exitCode = 1;
        try
        {
            _phase = "warmup";
            for (var i = 0; i < 100; i++)
            {
                await Switch(window, i, measured: false);
                if ((i + 1) % 20 == 0) Console.WriteLine($"Warmup {i + 1}/100");
            }
            await Task.Delay(5000);
            Samples.Add(Capture(0));
            _phase = "switches";
            heartbeat.Restart();
            for (var i = 0; i < _switches; i++)
            {
                await Switch(window, i, measured: true);
                _completed++;
                if (_completed % 20 != 0) continue;
                await Task.Delay(500);
                var sample = Capture(_completed);
                Samples.Add(sample);
                if (_completed % 100 == 0)
                    Console.WriteLine($"{_completed}/{_switches}: {sample.PrivateMiB:F1} MiB private, {sample.Handles} handles, {sample.Threads} threads");
            }
            _phase = "idle";
            timer.Stop();
            Console.WriteLine("Switches complete; measuring idle CPU for 60 seconds.");
            await Task.Delay(5000);
            using (var process = Process.GetCurrentProcess())
            {
                var cpu = process.TotalProcessorTime;
                var interval = Stopwatch.StartNew();
                await Task.Delay(60_000);
                process.Refresh();
                idle = new { seconds = interval.Elapsed.TotalSeconds, cpuPercentOfOneCore = 100 * (process.TotalProcessorTime - cpu).TotalSeconds / interval.Elapsed.TotalSeconds };
                modules = process.Modules.Cast<ProcessModule>().Select(module => module.ModuleName).ToArray();
            }
            Samples.Add(Capture(_completed));
            var quarter = Math.Max(1, (Samples.Count - 2) / 4);
            var early = Samples.Skip(1).Take(quarter).ToArray();
            var late = Samples.TakeLast(quarter).ToArray();
            Check("Private commit growth between first/last quarters", late.Average(s => s.PrivateMiB) - early.Average(s => s.PrivateMiB), Math.Max(20, early.Average(s => s.PrivateMiB) * .1), failures);
            Check("Handle growth between first/last quarters", late.Average(s => s.Handles) - early.Average(s => s.Handles), 32, failures);
            Check("GDI object growth between first/last quarters", late.Average(s => s.GdiObjects) - early.Average(s => s.GdiObjects), 16, failures);
            Check("USER object growth between first/last quarters", late.Average(s => s.UserObjects) - early.Average(s => s.UserObjects), 16, failures);
            _phase = "rapid navigation";
            Console.WriteLine("Checking overlapping opens and close cancellation.");
            await RapidNavigation(window);
            _phase = "close cancellation";
            await CloseDuringLoad(window);
            exitCode = failures.Count == 0 ? 0 : 1;
        }
        catch (Exception exception) { failures.Add($"{_phase}: {exception}"); }
        finally
        {
            timer.Stop();
            Directory.CreateDirectory(Path.GetDirectoryName(_report)!);
            File.WriteAllText(_report, JsonSerializer.Serialize(new
            {
                passed = exitCode == 0, completedSwitches = _completed, warmupSwitches = 100,
                lowMemory = _lowMemory,
                elapsedSeconds = clock.Elapsed.TotalSeconds, runtime = RuntimeInformation.FrameworkDescription,
                recordedUtc = DateTimeOffset.UtcNow, processor = Environment.GetEnvironmentVariable("PROCESSOR_IDENTIFIER"),
                os = RuntimeInformation.OSDescription, architecture = RuntimeInformation.ProcessArchitecture.ToString(),
                fixtures = _paths.Select(path => new { path, bytes = new FileInfo(path).Length }),
                openP95Milliseconds = Percentile(OpenMilliseconds, .95),
                heartbeatP95Milliseconds = Percentile(HeartbeatMilliseconds, .95),
                heartbeatMaxMilliseconds = HeartbeatMilliseconds.DefaultIfEmpty().Max(),
                heartbeatOver250Milliseconds = HeartbeatMilliseconds.Count(ms => ms > 250),
                idle, checks = Checks, samples = Samples, failures,
                nativeVlcLoaded = modules.Contains("libvlc.dll"),
                overlayModules = modules.Where(module => module.Contains("RTSS", StringComparison.OrdinalIgnoreCase) || module.Contains("Overlay", StringComparison.OrdinalIgnoreCase))
            }, new JsonSerializerOptions { WriteIndented = true }));
            foreach (var failure in failures) Console.Error.WriteLine(failure);
            Console.WriteLine($"Report: {_report}; {(exitCode == 0 ? "PASS" : "FAIL")}");
            if (window.IsVisible) await Close(window);
            lifetime.Shutdown(exitCode);
        }
    }

    private static async Task Switch(MainWindow window, int index, bool measured)
    {
        var path = _paths[index % _paths.Length];
        var watch = Stopwatch.StartNew();
        await Open(window, path).WaitAsync(TimeSpan.FromSeconds(30));
        var model = Model(window);
        if (model.IsEmpty || model.IsBusy || model.FileName != Path.GetFileName(path)) throw new InvalidOperationException(model.Status);
        if (Playback(window) is { } playback)
        {
            playback.Player.Volume = 0;
            await Until(() => model.IsVideo
                ? MediaField.GetValue(playback) is LibVLCSharp.Shared.Media media && media.Statistics.DisplayedPictures > 0
                : playback.Player.IsPlaying && playback.Player.Time > 0, "Playback did not produce frames/time");
        }
        else await Task.Delay(25);
        if (measured) OpenMilliseconds.Add(watch.Elapsed.TotalMilliseconds);
        foreach (var released in _paths.Where(candidate => candidate != path))
        {
            using var exclusive = new FileStream(released, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        }
    }

    private static async Task RapidNavigation(MainWindow window)
    {
        for (var burst = 0; burst < 20; burst++)
        {
            var tasks = Enumerable.Range(0, 20).Select(i => Open(window, _paths[i % 4])).ToList();
            // A failed newest request must not leave an older decode able to replace the next valid image.
            tasks.Add(Open(window, Path.Combine(Path.GetDirectoryName(_paths[0])!, "missing.jpg")));
            tasks.Add(Open(window, _paths[3]));
            await Task.WhenAll(tasks).WaitAsync(TimeSpan.FromSeconds(30));
            if (Model(window).FileName != Path.GetFileName(_paths[3]) || !Model(window).IsImage || Model(window).IsBusy)
                throw new InvalidOperationException("Rapid navigation left stale media or busy state.");
        }
        Checks.Add(new { name = "20 bursts of 22 overlapping opens; newest valid image wins", passed = true });
    }

    private static async Task CloseDuringLoad(MainWindow first)
    {
        await Close(first);
        foreach (var path in _paths.Concat([_paths[0], _paths[2]]))
        {
            var window = new MainWindow();
            window.Show();
            var pending = Open(window, path);
            await Task.Delay(1);
            var failed = Open(window, path + ".missing.jpg");
            await Close(window);
            await Task.WhenAll(pending, failed).WaitAsync(TimeSpan.FromSeconds(30));
            foreach (var released in _paths)
            {
                using var exclusive = new FileStream(released, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            }
        }
        Checks.Add(new { name = "Six closes during image/audio/video opens, including invalid newer requests; all files unlocked", passed = true });
    }

    private static async Task Close(MainWindow window)
    {
        var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        window.Closed += (_, _) => closed.TrySetResult();
        window.Close();
        await closed.Task.WaitAsync(TimeSpan.FromSeconds(30));
    }

    private static async Task Until(Func<bool> ready, string message)
    {
        var watch = Stopwatch.StartNew();
        while (!ready())
        {
            if (watch.Elapsed > TimeSpan.FromSeconds(15)) throw new TimeoutException(message);
            await Task.Delay(20);
        }
    }

    private static Snapshot Capture(int switches)
    {
        using var process = Process.GetCurrentProcess();
        return new(switches, process.PrivateMemorySize64 / 1048576d, process.WorkingSet64 / 1048576d,
            GC.GetTotalMemory(false) / 1048576d, process.HandleCount, process.Threads.Count,
            GetGuiResources(process.Handle, 0), GetGuiResources(process.Handle, 1));
    }

    private static void Check(string name, double growth, double limit, List<string> failures)
    {
        var passed = growth <= limit;
        Checks.Add(new { name, growth, limit, passed });
        if (!passed) failures.Add($"{name}: {growth:F2} exceeds {limit:F2}");
    }

    private static double Percentile(List<double> values, double percentile) => values.Count == 0 ? 0 : values.Order().ElementAt((int)Math.Ceiling(values.Count * percentile) - 1);
    [DllImport("user32.dll")] private static extern int GetGuiResources(nint process, int flags);
    private sealed record Snapshot(int Switches, double PrivateMiB, double WorkingSetMiB, double ManagedMiB, int Handles, int Threads, int GdiObjects, int UserObjects);
}
