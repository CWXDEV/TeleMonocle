using System.Globalization;
using System.Text;
using TeleMonocle.Core;

namespace TeleMonocle.Media;

/// <summary>
/// LibVLC 3 decodes one audio track at a time, and its audio slaves lose their place on seek. To hear several
/// tracks together, FFmpeg writes a playback copy of the video: the original video, subtitle and font streams
/// copied unchanged, plus the chosen audio tracks summed into one lossless track. Playing that copy keeps every
/// stream in a single input on a single clock, so sync, seeking, pausing, speed and volume behave as normal.
/// </summary>
public sealed class AudioTrackMixer(MediaTools tools)
{
    private static readonly TimeSpan StaleAge = TimeSpan.FromDays(1);
    private const long SpaceMargin = 256L * 1024 * 1024;

    public static string CacheDirectory { get; } = Path.Combine(Path.GetTempPath(), "TeleMonocle", "audio-mix");

    /// <param name="channels">Channel count of each audio stream in the file, from <see cref="MediaProbe.AudioChannels"/>.</param>
    public static string MixFilter(AudioTrackMix mix, IReadOnlyList<int>? channels = null)
    {
        if (!mix.IsMixed) throw new ArgumentException("Choose at least two audio tracks to mix.", nameof(mix));
        int Channels(int track) => channels is not null && track < channels.Count ? channels[track] : 2;
        // Mono tracks stay mono together. Otherwise mix in stereo: mono tracks go to both speakers at full level,
        // as a player would play them, and surround tracks fold down to stereo.
        var layout = mix.Tracks.All(track => Channels(track) == 1) ? "mono" : "stereo";
        var filter = new StringBuilder();
        foreach (var track in mix.Tracks)
        {
            // Pad each track from the file start so tracks that begin late, or have gaps, stay aligned with the video.
            filter.Append(CultureInfo.InvariantCulture, $"[0:a:{track}]aresample=async=1:first_pts=0,");
            if (layout == "stereo" && Channels(track) == 1) filter.Append("pan=stereo|c0=c0|c1=c0,");
            filter.Append(CultureInfo.InvariantCulture, $"aformat=sample_fmts=fltp:sample_rates=48000:channel_layouts={layout}[a{track}];");
        }
        foreach (var track in mix.Tracks) filter.Append(CultureInfo.InvariantCulture, $"[a{track}]");
        // normalize=0 sums the tracks at their own levels, as if each played through its own speaker.
        filter.Append(CultureInfo.InvariantCulture, $"amix=inputs={mix.Tracks.Count}:duration=longest:dropout_transition=0:normalize=0[mix]");
        return filter.ToString();
    }

    /// <param name="subtitleCodec">"copy" keeps subtitles as they are, "srt" converts text subtitles, null leaves them out.</param>
    public static IReadOnlyList<string> BuildArguments(string source, AudioTrackMix mix, string output, string? subtitleCodec = "copy",
        IReadOnlyList<int>? channels = null)
    {
        var arguments = new List<string>
        {
            "-hide_banner", "-nostdin", "-v", "error", "-y", "-i", Path.GetFullPath(source),
            "-filter_complex", MixFilter(mix, channels), "-map", "0:V?", "-map", "[mix]"
        };
        if (subtitleCodec is not null) arguments.AddRange(["-map", "0:s?", "-map", "0:t?"]);
        arguments.AddRange(["-c", "copy", "-c:a", "flac", "-sample_fmt", "s32"]);
        if (subtitleCodec is not null) arguments.AddRange(["-c:s", subtitleCodec]);
        arguments.AddRange(["-map_chapters", "0",
            "-progress", "pipe:1", "-nostats", "-f", "matroska", output]);
        return arguments;
    }

    /// <summary>Writes a playback copy of <paramref name="source"/> with the chosen tracks mixed, and returns its path.</summary>
    public async Task<string> MixAsync(string source, AudioTrackMix mix, TimeSpan duration, IProgress<double>? progress,
        CancellationToken cancellationToken)
    {
        source = Path.GetFullPath(source);
        Directory.CreateDirectory(CacheDirectory);
        EnsureSpace(source);
        var probe = await new FFmpegExporter(tools).ProbeAsync(source, cancellationToken);
        if (probe.AudioStreams != mix.TrackCount) throw new InvalidDataException("The checked audio tracks no longer match this file.");
        if (duration <= TimeSpan.Zero) duration = probe.Duration;
        var name = Path.GetFileNameWithoutExtension(source);
        if (name.Length > 40) name = name[..40];
        var output = Path.Combine(CacheDirectory, $"{name}.{Guid.NewGuid():N}.mkv");
        var partial = output + ".partial";
        void Report(string line)
        {
            if (duration > TimeSpan.Zero && line.StartsWith("out_time_us=", StringComparison.Ordinal) &&
                long.TryParse(line.AsSpan(12), out var microseconds))
                progress?.Report(Math.Clamp(microseconds / 1_000_000d / duration.TotalSeconds, 0, .99));
        }
        try
        {
            // Some subtitle formats cannot be copied into Matroska: MP4 timed text converts to SRT, and anything
            // else that still fails is left out. FFmpeg rejects these while writing the header, so retries are quick.
            string?[] subtitleCodecs = ["copy", "srt", null];
            for (var attempt = 0; ; attempt++)
            {
                try
                {
                    await FFmpegExporter.RunAsync(tools.FFmpeg, BuildArguments(source, mix, partial, subtitleCodecs[attempt], probe.AudioChannels), Report, cancellationToken);
                    break;
                }
                catch (InvalidOperationException exception) when (!cancellationToken.IsCancellationRequested &&
                    attempt < subtitleCodecs.Length - 1 && IsSubtitleFailure(exception.Message)) { }
            }
            if (new FileInfo(partial).Length == 0) throw new InvalidDataException("Mixing the audio tracks produced no output.");
            File.Move(partial, output);
            progress?.Report(1);
            return output;
        }
        finally { TryDelete(partial); }
    }

    public static bool IsSubtitleFailure(string error) =>
        error.Contains("Subtitle", StringComparison.OrdinalIgnoreCase) ||
        error.Contains("Could not write header", StringComparison.OrdinalIgnoreCase) ||
        error.Contains("Error while opening encoder", StringComparison.OrdinalIgnoreCase);

    private static void EnsureSpace(string source)
    {
        try
        {
            var needed = new FileInfo(source).Length + SpaceMargin;
            var drive = new DriveInfo(Path.GetPathRoot(CacheDirectory)!);
            if (drive.IsReady && drive.AvailableFreeSpace < needed)
                throw new IOException(FormattableString.Invariant(
                    $"Mixing audio tracks needs about {needed / 1_073_741_824d:0.#} GiB free on {drive.Name}."));
        }
        catch (ArgumentException) { }
    }

    public static void TryDelete(string? path)
    {
        if (path is null) return;
        try { File.Delete(path); }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>Deletes playback copies left behind by a crash. Files still open elsewhere are skipped.</summary>
    public static void PurgeStale(TimeSpan? maximumAge = null)
    {
        try
        {
            if (!Directory.Exists(CacheDirectory)) return;
            var cutoff = DateTime.UtcNow - (maximumAge ?? StaleAge);
            foreach (var file in new DirectoryInfo(CacheDirectory).EnumerateFiles())
                if (file.LastWriteTimeUtc < cutoff) TryDelete(file.FullName);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { }
    }
}
