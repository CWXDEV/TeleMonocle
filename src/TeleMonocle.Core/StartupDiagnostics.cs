using System.Diagnostics;

namespace TeleMonocle.Core;

public static class StartupDiagnostics
{
    private static readonly string? LogPath = Environment.GetEnvironmentVariable("TELEMONOCLE_STARTUP_LOG")
        ?? Environment.GetEnvironmentVariable("MEDIAVIEWER_STARTUP_LOG");
    private static readonly long Started = Stopwatch.GetTimestamp();
    private static readonly object Gate = new();
    public static bool Enabled => !string.IsNullOrWhiteSpace(LogPath);

    public static void Write(string message)
    {
        if (!Enabled) return;
        try
        {
            lock (Gate)
                File.AppendAllText(LogPath!, $"{DateTimeOffset.Now:O} +{Stopwatch.GetElapsedTime(Started).TotalSeconds:F3}s [{Environment.ProcessId}] {message}{Environment.NewLine}");
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException) { }
    }
}
