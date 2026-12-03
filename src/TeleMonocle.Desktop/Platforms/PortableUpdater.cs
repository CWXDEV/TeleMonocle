using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO.Compression;
using System.Runtime.InteropServices;

namespace TeleMonocle.Desktop.Platforms;

internal static class PortableUpdater
{
    private const string WorkPrefix = ".telemonocle-update-";
    private const string ResultFile = "result.txt";

    internal static string CreateWork(string root)
    {
        PortablePackage.RejectLink(Path.TrimEndingDirectorySeparator(root));
        return Directory.CreateDirectory(Path.Combine(root, WorkPrefix + Guid.NewGuid().ToString("N"))).FullName;
    }

    internal static async Task PrepareAsync(string work, ReleaseUpdate update, IProgress<int> progress, CancellationToken cancellation)
    {
        var archive = Path.Combine(work, "update.zip");
        var payload = Path.Combine(work, "payload");
        await GitHubUpdates.DownloadAsync(update, archive, progress, cancellation).ConfigureAwait(false);
        await Task.Run(() =>
        {
            using (var zip = ZipFile.OpenRead(archive))
            {
                if (zip.Entries.Sum(entry => entry.Length) > 1024L * 1024 * 1024)
                    throw new InvalidDataException("The extracted update is too large.");
                zip.ExtractToDirectory(payload);
            }
            if (PortablePackage.Read(payload, verifyFiles: true).Version != update.Version)
                throw new InvalidDataException("The version inside the update did not match the GitHub release.");
            cancellation.ThrowIfCancellationRequested();
            File.Delete(archive);
        }, cancellation).ConfigureAwait(false);
    }

    internal static void Start(string work, bool lowMemory)
    {
        var helper = Path.Combine(work, "Updater.exe");
        File.Copy(Path.Combine(AppContext.BaseDirectory, PortablePackage.Executable), helper);
        var start = new ProcessStartInfo(helper) { UseShellExecute = false, WorkingDirectory = work };
        start.ArgumentList.Add("--apply-portable-update");
        start.ArgumentList.Add(Environment.ProcessId.ToString(CultureInfo.InvariantCulture));
        if (lowMemory) start.ArgumentList.Add("--low-memory");
        using var process = Process.Start(start) ?? throw new InvalidOperationException("The updater could not start.");
    }

    internal static int ApplyAndRestart(int parentId, bool lowMemory)
    {
        var work = Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory);
        var workName = Path.GetFileName(work);
        var root = Path.GetDirectoryName(work);
        if (root is null || !IsWorkName(workName)) return 1;

        string result;
        try
        {
            PortablePackage.RejectLink(work);
            if (!WaitForExit(parentId)) throw new IOException("Close TeleMonocle before applying the update.");
            using var gate = LockForUpdate(root);
            PortablePackage.Apply(root, Path.Combine(work, "payload"), Path.Combine(work, "backup"));
            result = "TeleMonocle updated successfully.";
        }
        catch (AggregateException error)
        {
            ShowError(error.Message);
            return 1;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidOperationException or InvalidDataException)
        {
            result = "Could not install the update. " + error.Message;
        }

        try
        {
            File.WriteAllText(Path.Combine(work, ResultFile), result);
            var start = new ProcessStartInfo(Path.Combine(root, PortablePackage.Executable)) { UseShellExecute = false, WorkingDirectory = root };
            start.ArgumentList.Add("--finish-portable-update");
            start.ArgumentList.Add(workName);
            start.ArgumentList.Add(Environment.ProcessId.ToString(CultureInfo.InvariantCulture));
            if (lowMemory) start.ArgumentList.Add("--low-memory");
            using var process = Process.Start(start) ?? throw new InvalidOperationException("TeleMonocle could not restart.");
            return 0;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidOperationException or Win32Exception)
        {
            ShowError($"{result}\n{error.Message}");
            return 1;
        }
    }

    internal static string Finish(string workName, int helperId)
    {
        if (!IsWorkName(workName) || !WaitForExit(helperId)) return "";
        var work = Path.Combine(AppContext.BaseDirectory, workName);
        try
        {
            PortablePackage.RejectLink(work);
            var result = File.ReadAllText(Path.Combine(work, ResultFile));
            RemoveWork(work);
            return result;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return ""; }
    }

    internal static void RemoveWork(string work)
    {
        if (!IsWorkName(Path.GetFileName(work))) return;
        try
        {
            PortablePackage.RejectLink(work);
            Directory.Delete(work, recursive: true);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
    }

    private static bool IsWorkName(string name) => name.StartsWith(WorkPrefix, StringComparison.Ordinal) &&
        Guid.TryParseExact(name.AsSpan(WorkPrefix.Length), "N", out _);

    private static FileStream LockForUpdate(string root)
    {
        try { return PortablePackage.OpenLock(root, FileShare.None); }
        catch (IOException error) { throw new IOException("Close the other TeleMonocle windows and try again.", error); }
    }

    private static bool WaitForExit(int pid)
    {
        try
        {
            using var process = Process.GetProcessById(pid);
            return process.WaitForExit(30_000);
        }
        catch (ArgumentException) { return true; }
    }

    private static void ShowError(string message) => MessageBoxW(IntPtr.Zero, message, "TeleMonocle update", 0x10);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int MessageBoxW(IntPtr window, string message, string title, uint type);
}
