using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using TeleMonocle.Core;
using Microsoft.Win32;

namespace TeleMonocle.Desktop.Platforms;

[SupportedOSPlatform("windows")]
public sealed class WindowsFileAssociations(RegistryKey userRoot)
{
    // Keep the original ProgIDs so Windows can retain existing file defaults.
    public const string ApplicationId = "WindowsPhotoAlt.MediaViewer";
    public const string ApplicationKey = @"Software\WindowsPhotoAlt\MediaViewer";
    private const string CapabilitiesKey = ApplicationKey + @"\Capabilities";
    private const string ExplorerClassRoot = @"Software\Classes\CLSID\";
    private static readonly (MediaKind Kind, string[] Extensions)[] Formats =
    [
        (MediaKind.Image, MediaFile.ImageExtensions),
        (MediaKind.Video, MediaFile.VideoExtensions),
        (MediaKind.Audio, MediaFile.AudioExtensions)
    ];

    public bool IsRegistered(string executablePath)
    {
        try
        {
            using var registration = userRoot.OpenSubKey(ApplicationKey);
            return string.Equals(registration?.GetValue("ExecutablePath") as string, Path.GetFullPath(executablePath), StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or System.Security.SecurityException) { return false; }
    }

    public void Register(string executablePath)
    {
        var executable = Path.GetFullPath(executablePath);
        if (!File.Exists(executable) || !Path.GetExtension(executable).Equals(".exe", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Register a published TeleMonocle executable.");
        string? previousExecutable;
        using (var previous = userRoot.OpenSubKey(ApplicationKey)) previousExecutable = previous?.GetValue("ExecutablePath") as string;
        var command = $"\"{executable}\" \"%1\"";
        var icon = $"\"{executable}\",0";
        var explorerClassId = ExplorerOpen.ClassIdFor(executable).ToString("B");
        using (var server = userRoot.CreateSubKey(ExplorerClassRoot + explorerClassId + @"\LocalServer32"))
            server.SetValue("", $"\"{executable}\" --explorer-open");
        using (var application = userRoot.CreateSubKey(ApplicationKey)) application.SetValue("ExecutablePath", executable);
        using (var capabilities = userRoot.CreateSubKey(CapabilitiesKey))
        {
            capabilities.SetValue("ApplicationName", "TeleMonocle");
            capabilities.SetValue("ApplicationDescription", "Open images, video and music in independent windows.");
            capabilities.SetValue("ApplicationIcon", icon);
        }
        using (var registered = userRoot.CreateSubKey(@"Software\RegisteredApplications")) registered.SetValue(ApplicationId, CapabilitiesKey);
        var applicationsKey = @"Software\Classes\Applications\" + Path.GetFileName(executable);
        using (var application = userRoot.CreateSubKey(applicationsKey))
        {
            application.SetValue("FriendlyAppName", "TeleMonocle");
            application.SetValue("WindowsPhotoAltOwner", ApplicationId);
            application.SetValue("ExecutablePath", executable);
        }
        using (var defaultIcon = userRoot.CreateSubKey(applicationsKey + @"\DefaultIcon")) defaultIcon.SetValue("", icon);
        SetOpenCommand(applicationsKey, command, explorerClassId);
        foreach (var (kind, extensions) in Formats)
        {
            var programId = ApplicationId + "." + kind;
            var programKey = @"Software\Classes\" + programId;
            using (var program = userRoot.CreateSubKey(programKey)) program.SetValue("", "TeleMonocle " + kind.ToString().ToLowerInvariant());
            using (var defaultIcon = userRoot.CreateSubKey(programKey + @"\DefaultIcon")) defaultIcon.SetValue("", icon);
            SetOpenCommand(programKey, command, explorerClassId);
            foreach (var extension in extensions)
            {
                using (var choices = userRoot.CreateSubKey(@"Software\Classes\" + extension + @"\OpenWithProgids"))
                    choices.SetValue(programId, Array.Empty<byte>(), RegistryValueKind.None);
                using (var associations = userRoot.CreateSubKey(CapabilitiesKey + @"\FileAssociations")) associations.SetValue(extension, programId);
                using (var supported = userRoot.CreateSubKey(applicationsKey + @"\SupportedTypes")) supported.SetValue(extension, "");
            }
        }
        if (previousExecutable is not null && !previousExecutable.Equals(executable, StringComparison.OrdinalIgnoreCase))
        {
            userRoot.DeleteSubKeyTree(ExplorerClassRoot + ExplorerOpen.ClassIdFor(previousExecutable).ToString("B"),
                throwOnMissingSubKey: false);
            if (!Path.GetFileName(previousExecutable).Equals(Path.GetFileName(executable), StringComparison.OrdinalIgnoreCase))
                DeleteOwnedApplication(previousExecutable);
        }
    }

    public bool Unregister(string executablePath)
    {
        if (!IsRegistered(executablePath)) return false;
        foreach (var (kind, extensions) in Formats)
        {
            var programId = ApplicationId + "." + kind;
            foreach (var extension in extensions)
            {
                using var choices = userRoot.OpenSubKey(@"Software\Classes\" + extension + @"\OpenWithProgids", writable: true);
                choices?.DeleteValue(programId, throwOnMissingValue: false);
            }
            userRoot.DeleteSubKeyTree(@"Software\Classes\" + programId, throwOnMissingSubKey: false);
        }
        DeleteOwnedApplication(executablePath);
        userRoot.DeleteSubKeyTree(ExplorerClassRoot + ExplorerOpen.ClassIdFor(executablePath).ToString("B"), throwOnMissingSubKey: false);
        using (var registered = userRoot.OpenSubKey(@"Software\RegisteredApplications", writable: true))
            registered?.DeleteValue(ApplicationId, throwOnMissingValue: false);
        userRoot.DeleteSubKeyTree(ApplicationKey, throwOnMissingSubKey: false);
        return true;
    }

    private void DeleteOwnedApplication(string executable)
    {
        var key = @"Software\Classes\Applications\" + Path.GetFileName(executable);
        bool owned;
        using (var application = userRoot.OpenSubKey(key))
            owned = application?.GetValue("WindowsPhotoAltOwner") as string == ApplicationId &&
                string.Equals(application.GetValue("ExecutablePath") as string, Path.GetFullPath(executable), StringComparison.OrdinalIgnoreCase);
        if (owned) userRoot.DeleteSubKeyTree(key, throwOnMissingSubKey: false);
    }

    private void SetOpenCommand(string key, string command, string explorerClassId)
    {
        using (var verb = userRoot.CreateSubKey(key + @"\shell\open"))
            verb.SetValue("MultiSelectModel", "Player");
        using var open = userRoot.CreateSubKey(key + @"\shell\open\command");
        open.SetValue("", command);
        open.SetValue("DelegateExecute", explorerClassId);
    }

    public static void NotifyShell() => SHChangeNotify(0x08000000, 0, IntPtr.Zero, IntPtr.Zero);

    [DllImport("shell32.dll", ExactSpelling = true)]
    private static extern void SHChangeNotify(int eventId, uint flags, IntPtr item1, IntPtr item2);
}
