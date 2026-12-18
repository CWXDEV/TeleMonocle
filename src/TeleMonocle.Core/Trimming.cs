namespace TeleMonocle.Core;

public enum TrimMode { FastCopy, Accurate }

public sealed record TrimRange(TimeSpan Start, TimeSpan End)
{
    public TimeSpan Duration => End - Start;

    public void Validate(TimeSpan duration)
    {
        if (Start < TimeSpan.Zero || End <= Start || End > duration)
            throw new ArgumentException("Choose a start before the end, within the video's duration.");
    }
}

public sealed record AudioTrackSelection(int Index, int TrackCount);

public sealed record TrimRequest(string Source, string Destination, TrimRange Range, TrimMode Mode)
{
    public AudioTrackSelection? AudioTrack { get; init; }
    /// <summary>Audio tracks to mix into the accurate export. When set, it takes the place of <see cref="AudioTrack"/>.</summary>
    public AudioTrackMix? AudioMix { get; init; }
    public VideoCrop? Crop { get; init; }
    public bool EndAtSourceDuration { get; init; }

    public void Validate(TimeSpan duration)
    {
        Range.Validate(duration);
        if (Crop is not null && Mode != TrimMode.Accurate)
            throw new ArgumentException("Cropping requires accurate export.");
        var comparison = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS()
            ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        if (string.Equals(Path.GetFullPath(Source), Path.GetFullPath(Destination), comparison))
            throw new ArgumentException("Save the trimmed video to a different file.");
        if (File.Exists(Destination))
            throw new IOException("That destination already exists. Choose a new filename.");
        var extension = Path.GetExtension(Destination).ToLowerInvariant();
        if (Mode == TrimMode.Accurate && extension is not (".mp4" or ".webm"))
            throw new ArgumentException("Accurate exports support MP4 and WebM.");
        if (Mode == TrimMode.FastCopy && !string.Equals(Path.GetExtension(Source), extension, StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Fast copy keeps the original container. Use the same file extension.");
    }
}

public sealed record MediaProbe(TimeSpan Duration, bool HasVideo, bool HasAudio, bool IsHdr, int VideoStreams, int AudioStreams, int SubtitleStreams)
{
    public int VideoWidth { get; init; }
    public int VideoHeight { get; init; }
    public double VideoSampleAspectRatio { get; init; } = 1;
    /// <summary>Channel count of each audio stream, in file order.</summary>
    public IReadOnlyList<int> AudioChannels { get; init; } = [];
}

public interface IVideoExporter
{
    Task<MediaProbe> ProbeAsync(string path, CancellationToken cancellationToken);
    Task ExportAsync(TrimRequest request, IProgress<double>? progress, CancellationToken cancellationToken);
}
