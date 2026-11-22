namespace TeleMonocle.Media;

public sealed record MediaTools(string FFmpeg, string FFprobe)
{
    public static MediaTools Discover()
    {
        var configured = Environment.GetEnvironmentVariable("TELEMONOCLE_FFMPEG_DIR")
            ?? Environment.GetEnvironmentVariable("MEDIAVIEWER_FFMPEG_DIR");
        var directories = new List<string>();
        if (!string.IsNullOrWhiteSpace(configured)) directories.Add(configured);
        directories.Add(Path.Combine(AppContext.BaseDirectory, "tools"));
        for (var parent = new DirectoryInfo(AppContext.BaseDirectory); parent is not null; parent = parent.Parent)
            directories.Add(Path.Combine(parent.FullName, ".tools", "ffmpeg", "bin"));
        directories.AddRange((Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator));
        var suffix = OperatingSystem.IsWindows() ? ".exe" : "";
        foreach (var directory in directories.Where(d => !string.IsNullOrWhiteSpace(d)))
        {
            var ffmpeg = Path.Combine(directory.Trim('"'), "ffmpeg" + suffix);
            var ffprobe = Path.Combine(directory.Trim('"'), "ffprobe" + suffix);
            if (File.Exists(ffmpeg) && File.Exists(ffprobe))
                return new(Path.GetFullPath(ffmpeg), Path.GetFullPath(ffprobe));
        }
        throw new FileNotFoundException("FFmpeg tools were not found. Run scripts/Install-MediaTools.ps1, or set TELEMONOCLE_FFMPEG_DIR to their bin directory.");
    }
}
