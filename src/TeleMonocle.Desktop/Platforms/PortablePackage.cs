using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace TeleMonocle.Desktop.Platforms;

internal sealed record PortablePackage(Version Version, HashSet<string> Files)
{
    internal const string Manifest = "telemonocle-package.txt";
    internal const string Executable = "TeleMonocle.exe";
    private const string VlcPluginCache = "libvlc/win-x64/plugins/plugins.dat";
    private static readonly string[] Required = [Executable, "libvlc/win-x64/libvlc.dll", VlcPluginCache,
        "tools/ffmpeg.exe", "tools/ffprobe.exe"];

    internal static bool HasBundledVlcCache(string root) =>
        OperatingSystem.IsWindows() && RuntimeInformation.ProcessArchitecture == Architecture.X64 &&
        File.Exists(Path.Combine(root, Manifest)) && File.Exists(Path.Combine(root, VlcPluginCache));

    internal static Version? InstalledVersion(string root)
    {
        if (!File.Exists(Path.Combine(root, Manifest))) return null;
        using var manifest = File.OpenText(SafePath(root, Manifest));
        return ReadVersion(manifest.ReadLine());
    }

    internal static PortablePackage Read(string root, bool verifyFiles)
    {
        var lines = File.ReadAllLines(SafePath(root, Manifest));
        var version = ReadVersion(lines.FirstOrDefault());
        var files = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { Manifest };
        foreach (var file in lines.Skip(1))
        {
            var path = SafePath(root, file);
            if (!files.Add(file) || (verifyFiles && !File.Exists(path)))
                throw new InvalidDataException($"Invalid package entry: {file}");
        }
        if (!Required.All(files.Contains)) throw new InvalidDataException("The update package is missing required files.");
        return new(version, files);
    }

    internal static FileStream OpenLock(string root, FileShare sharing)
    {
        var state = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MediaViewer");
        Directory.CreateDirectory(state);
        var id = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Path.TrimEndingDirectorySeparator(root).ToUpperInvariant())));
        return new FileStream(Path.Combine(state, $"update-{id}.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, sharing);
    }

    internal static void Apply(string root, string payload, string backup)
    {
        var current = Read(root, verifyFiles: false);
        var next = Read(payload, verifyFiles: true);
        if (next.Version <= current.Version) throw new InvalidOperationException("This update is already installed or is older than this copy.");

        var files = current.Files.Union(next.Files, StringComparer.OrdinalIgnoreCase)
            .OrderBy(file => file.Equals(Executable, StringComparison.OrdinalIgnoreCase)).ToArray();
        foreach (var file in files)
        {
            var destination = SafePath(root, file);
            if (Directory.Exists(destination) || (!current.Files.Contains(file) && File.Exists(destination)))
                throw new IOException($"A file or folder that belongs to you conflicts with the update: {file}");
        }

        var moved = new List<(string Original, string Backup)>(files.Length);
        var installed = new List<string>(files.Length);
        try
        {
            foreach (var file in files)
            {
                var destination = SafePath(root, file);
                if (File.Exists(destination))
                {
                    var old = SafePath(backup, file);
                    Directory.CreateDirectory(Path.GetDirectoryName(old)!);
                    File.Move(destination, old);
                    moved.Add((destination, old));
                }
                if (!next.Files.Contains(file)) continue;
                Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                File.Move(SafePath(payload, file), destination);
                installed.Add(destination);
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            var rollbackErrors = new List<Exception>();
            foreach (var path in installed.AsEnumerable().Reverse())
            {
                try { File.Delete(path); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { rollbackErrors.Add(e); }
            }
            foreach (var (original, old) in moved.AsEnumerable().Reverse())
            {
                try { File.Move(old, original); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { rollbackErrors.Add(e); }
            }
            if (rollbackErrors.Count > 0)
                throw new AggregateException($"The update could not restore all files. The backup is in {backup}", [error, .. rollbackErrors]);
            throw;
        }
    }

    internal static string SafePath(string root, string relative)
    {
        var path = root;
        foreach (var part in relative.Split('/'))
        {
            if (part.Length == 0 || part.EndsWith('.') || part.EndsWith(' ') || part.Any(char.IsControl) ||
                part.IndexOfAny(['\\', ':', '*', '?', '"', '<', '>', '|']) >= 0 ||
                part.StartsWith(".telemonocle-update-", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException($"Invalid package path: {relative}");
            path = Path.Combine(path, part);
            RejectLink(path);
        }
        return path;
    }

    internal static void RejectLink(string path)
    {
        try
        {
            if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                throw new IOException($"The update cannot replace a redirected file or folder: {path}");
        }
        catch (FileNotFoundException) { }
        catch (DirectoryNotFoundException) { }
    }

    private static Version ReadVersion(string? value) => Version.TryParse(value, out var version) && version.Build >= 0 && version.Revision < 0
        ? version : throw new InvalidDataException("The package has an invalid TeleMonocle version.");
}
