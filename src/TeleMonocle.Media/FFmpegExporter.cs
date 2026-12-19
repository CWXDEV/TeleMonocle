using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using TeleMonocle.Core;

namespace TeleMonocle.Media;

public sealed class FFmpegExporter(MediaTools tools) : IVideoExporter
{
    private readonly SemaphoreSlim _exportLock = new(1, 1);

    public async Task<MediaProbe> ProbeAsync(string path, CancellationToken cancellationToken)
    {
        var json = await RunAsync(tools.FFprobe,
            ["-v", "error", "-show_entries", "format=duration:stream=codec_type,color_transfer,duration,width,height,sample_aspect_ratio,channels:stream_side_data=rotation", "-of", "json", Path.GetFullPath(path)],
            null, cancellationToken);
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        var duration = 0d;
        if (root.TryGetProperty("format", out var format) && format.TryGetProperty("duration", out var value))
            double.TryParse(value.GetString(), CultureInfo.InvariantCulture, out duration);
        int video = 0, audio = 0, subtitles = 0, width = 0, height = 0;
        var sampleAspectRatio = 1d;
        bool hdr = false;
        var audioChannels = new List<int>();
        foreach (var stream in root.GetProperty("streams").EnumerateArray())
        {
            var type = stream.GetProperty("codec_type").GetString();
            if (type == "video")
            {
                if (video == 0) (width, height, sampleAspectRatio) = ReadVideoGeometry(stream);
                video++;
            }
            if (type == "audio")
            {
                audio++;
                audioChannels.Add(stream.TryGetProperty("channels", out var channels) && channels.TryGetInt32(out var count) ? count : 2);
            }
            if (type == "subtitle") subtitles++;
            if (stream.TryGetProperty("color_transfer", out var transfer) && transfer.GetString() is "smpte2084" or "arib-std-b67") hdr = true;
            if (stream.TryGetProperty("duration", out var streamDuration) &&
                double.TryParse(streamDuration.GetString(), CultureInfo.InvariantCulture, out var seconds))
                duration = Math.Max(duration, seconds);
        }
        if (!double.IsFinite(duration) || duration <= 0) throw new InvalidDataException("This file has no usable duration.");
        return new(TimeSpan.FromSeconds(duration), video > 0, audio > 0, hdr, video, audio, subtitles)
        {
            VideoWidth = width,
            VideoHeight = height,
            VideoSampleAspectRatio = sampleAspectRatio,
            AudioChannels = audioChannels
        };
    }

    private static (int Width, int Height, double SampleAspectRatio) ReadVideoGeometry(JsonElement stream)
    {
        var width = stream.TryGetProperty("width", out var w) && w.TryGetInt32(out var pixelsWide) ? pixelsWide : 0;
        var height = stream.TryGetProperty("height", out var h) && h.TryGetInt32(out var pixelsHigh) ? pixelsHigh : 0;
        var sampleAspectRatio = 1d;
        if (stream.TryGetProperty("sample_aspect_ratio", out var ratio) && ratio.GetString() is { } ratioText)
        {
            var separator = ratioText.IndexOf(':');
            if (separator > 0 && int.TryParse(ratioText.AsSpan(0, separator), NumberStyles.None, CultureInfo.InvariantCulture, out var numerator) &&
                int.TryParse(ratioText.AsSpan(separator + 1), NumberStyles.None, CultureInfo.InvariantCulture, out var denominator) &&
                numerator > 0 && denominator > 0)
                sampleAspectRatio = (double)numerator / denominator;
        }
        if (stream.TryGetProperty("side_data_list", out var sideData))
            foreach (var data in sideData.EnumerateArray())
                if (data.TryGetProperty("rotation", out var rotation) && rotation.TryGetDouble(out var degrees) &&
                    Math.Abs(Math.Abs(degrees % 180) - 90) < 1)
                    return (height, width, 1 / sampleAspectRatio);
        return (width, height, sampleAspectRatio);
    }

    public async Task ExportAsync(TrimRequest request, IProgress<double>? progress, CancellationToken cancellationToken)
    {
        if (!await _exportLock.WaitAsync(0, cancellationToken))
            throw new InvalidOperationException("Another export is already running.");
        string? temporary = null;
        try
        {
            var probe = await ProbeAsync(request.Source, cancellationToken);
            if (request.EndAtSourceDuration)
                request = request with { Range = request.Range with { End = probe.Duration } };
            request.Validate(probe.Duration);
            if (!probe.HasVideo) throw new InvalidDataException("This file has no video stream.");
            request.Crop?.Validate(probe.VideoWidth, probe.VideoHeight);
            if (request.Mode == TrimMode.Accurate && request.AudioTrack is { } track &&
                (track.Index < 0 || track.Index >= probe.AudioStreams || track.TrackCount != probe.AudioStreams))
                throw new InvalidDataException("The selected audio track could not be matched for export.");
            if (request.AudioMix is { IsMixed: true } mix && mix.TrackCount != probe.AudioStreams)
                throw new InvalidDataException("The checked audio tracks could not be matched for export.");
            if (request.Mode == TrimMode.Accurate && probe.IsHdr)
                throw new NotSupportedException("Accurate HDR export is not available yet. Use fast copy to retain the original video.");
            if (request.Mode == TrimMode.Accurate)
                await CheckEncodersAsync(Path.GetExtension(request.Destination), cancellationToken);

            var destination = Path.GetFullPath(request.Destination);
            temporary = Path.Combine(Path.GetDirectoryName(destination)!, $".{Path.GetFileNameWithoutExtension(destination)}.{Guid.NewGuid():N}.partial{Path.GetExtension(destination)}");
            var arguments = BuildArguments(request, temporary, probe.AudioChannels);
            await RunAsync(tools.FFmpeg, arguments, line =>
            {
                if (line.StartsWith("out_time_us=", StringComparison.Ordinal) &&
                    long.TryParse(line.AsSpan(12), out var microseconds))
                    progress?.Report(Math.Clamp(microseconds / 1_000_000d / request.Range.Duration.TotalSeconds, 0, .99));
            }, cancellationToken);
            var output = await ProbeAsync(temporary, cancellationToken);
            if (!output.HasVideo || new FileInfo(temporary).Length == 0)
                throw new InvalidDataException("The export did not produce a usable video.");
            if (request.Crop is { } crop && (output.VideoWidth != crop.Width || output.VideoHeight != crop.Height))
                throw new InvalidDataException("The exported video does not match the requested crop size.");
            if (request.Mode == TrimMode.Accurate && Math.Abs((output.Duration - request.Range.Duration).TotalSeconds) > .25)
                throw new InvalidDataException("The exported duration does not match the selected range.");
            cancellationToken.ThrowIfCancellationRequested();
            File.Move(temporary, destination, overwrite: false);
            temporary = null;
            progress?.Report(1);
        }
        finally
        {
            try { if (temporary is not null) File.Delete(temporary); }
            finally { _exportLock.Release(); }
        }
    }

    public static IReadOnlyList<string> BuildArguments(TrimRequest request, string output, IReadOnlyList<int>? audioChannels = null)
    {
        static string Seconds(TimeSpan time) => time.TotalSeconds.ToString("0.#########", CultureInfo.InvariantCulture);
        var arguments = new List<string> { "-hide_banner", "-nostdin", "-v", "error", "-n", "-ss", Seconds(request.Range.Start), "-i", Path.GetFullPath(request.Source), "-t", Seconds(request.Range.Duration) };
        if (request.Mode == TrimMode.FastCopy && request.AudioMix is { IsMixed: true } fastMix)
        {
            // Video and every original stream are still copied. Only the mix is encoded: it goes first as the default
            // audio track, so players hear the checked tracks together, and the original tracks follow unchanged.
            arguments.AddRange(["-filter_complex", AudioTrackMixer.MixFilter(fastMix, audioChannels),
                "-map", "0:v?", "-map", "[mix]", "-map", "0:a", "-map", "0:s?", "-map", "0:d?", "-map", "0:t?",
                "-c", "copy", "-c:a:0", FastCopyMixEncoder(request.Destination)]);
            if (FastCopyMixEncoder(request.Destination) is "aac" or "libopus" or "libmp3lame") arguments.AddRange(["-b:a:0", "256k"]);
            arguments.AddRange(["-disposition:a:0", "default",
                "-metadata:s:a:0", "title=" + MixTitle(fastMix), "-metadata:s:a:0", "handler_name=" + MixTitle(fastMix)]);
            for (var track = 1; track <= fastMix.TrackCount; track++)
                arguments.AddRange([FormattableString.Invariant($"-disposition:a:{track}"), "0"]);
            arguments.AddRange(["-map_metadata", "0"]);
        }
        else if (request.Mode == TrimMode.FastCopy)
            arguments.AddRange(["-map", "0", "-c", "copy", "-map_metadata", "0"]);
        else
        {
            if (request.AudioMix is { IsMixed: true } mix)
                arguments.AddRange(["-filter_complex", AudioTrackMixer.MixFilter(mix, audioChannels), "-map", "0:v:0", "-map", "[mix]"]);
            else
            {
                var audioMap = request.AudioTrack is { } track ? FormattableString.Invariant($"0:a:{track.Index}") : "0:a:0?";
                arguments.AddRange(["-map", "0:v:0", "-map", audioMap]);
            }
            arguments.AddRange(["-map_metadata", "-1", "-threads", "2"]);
            if (request.Crop is { } crop)
                arguments.AddRange(["-vf", CropFilter(crop)]);
            if (Path.GetExtension(request.Destination).Equals(".webm", StringComparison.OrdinalIgnoreCase))
                arguments.AddRange(["-c:v", "libvpx-vp9", "-crf", "31", "-b:v", "0", "-c:a", "libopus"]);
            else
            {
                var pixelFormat = request.Crop is { } size && (size.Width % 2 != 0 || size.Height % 2 != 0)
                    ? "yuv444p" : "yuv420p";
                if (request.Crop is null)
                    arguments.AddRange(["-vf", "pad=ceil(iw/2)*2:ceil(ih/2)*2"]);
                arguments.AddRange(["-c:v", "libx264", "-preset", "fast", "-crf", "20", "-pix_fmt", pixelFormat, "-c:a", "aac", "-movflags", "+faststart"]);
            }
        }
        arguments.AddRange(["-progress", "pipe:1", "-nostats", output]);
        return arguments;
    }

    // MP4 and MOV show a track name from handler_name; Matroska and WebM use title.
    private static string MixTitle(AudioTrackMix mix) => "Mix of tracks " + string.Join(" + ", mix.Tracks.Select(track => track + 1));

    /// <summary>The audio encoder for a fast-copy mix that the destination's container accepts.</summary>
    public static string FastCopyMixEncoder(string destination) => Path.GetExtension(destination).ToLowerInvariant() switch
    {
        ".webm" => "libopus",
        ".mkv" or ".mka" => "flac",
        ".avi" => "libmp3lame",
        _ => "aac"
    };

    private static string CropFilter(VideoCrop crop)
    {
        crop.Validate();
        if (crop.Origin is { } origin)
            return FormattableString.Invariant($"crop=w={crop.Width}:h={crop.Height}:x={origin.X}:y={origin.Y}:exact=1");
        var (horizontal, vertical) = crop.AnchorPosition;
        return FormattableString.Invariant(
            $"crop=w={crop.Width}:h={crop.Height}:x=trunc((iw-{crop.Width})*{horizontal}/2):y=trunc((ih-{crop.Height})*{vertical}/2):exact=1");
    }

    private async Task CheckEncodersAsync(string extension, CancellationToken cancellationToken)
    {
        var encoders = await RunAsync(tools.FFmpeg, ["-hide_banner", "-encoders"], null, cancellationToken);
        var needed = extension.Equals(".webm", StringComparison.OrdinalIgnoreCase)
            ? new[] { "libvpx-vp9", "libopus" } : ["libx264", "aac"];
        foreach (var encoder in needed)
            if (!encoders.Split('\n').Any(line => line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries) is var parts && parts.Length >= 2 && parts[1] == encoder))
                throw new NotSupportedException($"This FFmpeg build does not include the {encoder} encoder.");
    }

    internal static async Task<string> RunAsync(string executable, IEnumerable<string> arguments, Action<string>? onLine, CancellationToken cancellationToken)
    {
        var start = new ProcessStartInfo(executable) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true };
        foreach (var argument in arguments) start.ArgumentList.Add(argument);
        using var process = Process.Start(start) ?? throw new IOException("Could not start the media tool.");
        using var registration = cancellationToken.Register(() =>
        {
            try { if (!process.HasExited) process.Kill(entireProcessTree: true); }
            catch (InvalidOperationException) { }
        });
        var errorTask = ReadBoundedAsync(process.StandardError, null);
        var outputTask = ReadBoundedAsync(process.StandardOutput, onLine);
        await process.WaitForExitAsync(CancellationToken.None);
        var error = await errorTask;
        var output = await outputTask;
        cancellationToken.ThrowIfCancellationRequested();
        if (process.ExitCode != 0) throw new InvalidOperationException($"{Path.GetFileName(executable)} failed: {error.Trim()}");
        return output;
    }

    private static async Task<string> ReadBoundedAsync(StreamReader reader, Action<string>? onLine)
    {
        var text = new System.Text.StringBuilder();
        while (await reader.ReadLineAsync() is { } line)
        {
            onLine?.Invoke(line);
            text.AppendLine(line);
            if (text.Length > 65_536) text.Remove(0, text.Length - 65_536);
        }
        return text.ToString();
    }
}
