using System.Text.Json;
using System.Text.Json.Serialization;

namespace TeleMonocle.Desktop;

internal sealed record PlaybackRestartState(string? Path, string[] Queue, int QueueIndex, long Position,
    bool Playing, float? Speed, int? AudioTrack, int? SubtitleTrack, bool FullScreen)
{
    public int? SpeedIndex { get; init; }

    private static string StatePath(Guid id) => System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MediaViewer", $"restart-{id:N}.json");

    public void Write(Guid id)
    {
        var path = StatePath(id);
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
        using var stream = new FileStream(path, FileMode.CreateNew);
        JsonSerializer.Serialize(stream, this, PlaybackRestartJsonContext.Default.PlaybackRestartState);
    }

    public static PlaybackRestartState? Take(Guid id)
    {
        try
        {
            using var stream = File.OpenRead(StatePath(id));
            return JsonSerializer.Deserialize(stream, PlaybackRestartJsonContext.Default.PlaybackRestartState);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException) { return null; }
        finally { Delete(id); }
    }

    public static void Delete(Guid id)
    {
        try { File.Delete(StatePath(id)); }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { }
    }
}

[JsonSerializable(typeof(PlaybackRestartState))]
internal partial class PlaybackRestartJsonContext : JsonSerializerContext;
