using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using TeleMonocle.Core;
using TeleMonocle.Media;
using Xunit;

namespace TeleMonocle.IntegrationTests;

public sealed partial class AudioTrackMixerTests : IAsyncLifetime
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "TeleMonocle.Tests", Guid.NewGuid().ToString("N"));
    private MediaTools _tools = null!;

    public Task InitializeAsync()
    {
        _tools = MediaTools.Discover();
        Directory.CreateDirectory(_directory);
        return Task.CompletedTask;
    }

    public Task DisposeAsync()
    {
        Directory.Delete(_directory, recursive: true);
        return Task.CompletedTask;
    }

    [Fact]
    public void MixArgumentsSumOnlyTheCheckedTracksAndCopyEverythingElse()
    {
        var arguments = AudioTrackMixer.BuildArguments("clip.mkv", AudioTrackMix.Of([0, 2], 3), "out.mkv");
        var filter = arguments[arguments.ToList().IndexOf("-filter_complex") + 1];
        Assert.Contains("[0:a:0]", filter);
        Assert.Contains("[0:a:2]", filter);
        Assert.DoesNotContain("[0:a:1]", filter);
        Assert.Contains("amix=inputs=2", filter);
        Assert.Contains("normalize=0", filter);
        Assert.Contains("first_pts=0", filter);
        Assert.Equal(["-map", "0:V?", "-map", "[mix]", "-map", "0:s?", "-map", "0:t?"],
            arguments.SkipWhile(argument => argument != "-map").Take(8));
        Assert.Contains("flac", arguments);
        Assert.Equal("out.mkv", arguments[^1]);
    }

    [Fact]
    public void MixArgumentsCanLeaveSubtitlesOut()
    {
        var arguments = AudioTrackMixer.BuildArguments("clip.mp4", AudioTrackMix.Of([0, 1], 2), "out.mkv", subtitleCodec: null);
        Assert.DoesNotContain("0:s?", arguments);
        Assert.DoesNotContain("-c:s", arguments);
    }


    [Fact]
    public void MonoTracksMixInMono()
    {
        var filter = AudioTrackMixer.MixFilter(AudioTrackMix.Of([0, 1], 2), [1, 1]);
        Assert.Contains("channel_layouts=mono", filter);
        Assert.DoesNotContain("stereo", filter);
    }

    [Fact]
    public void MonoTracksPlayOnBothSpeakersAtFullLevelWhenMixedWithStereoOrSurround()
    {
        var filter = AudioTrackMixer.MixFilter(AudioTrackMix.Of([0, 1, 2], 3), [6, 1, 2]);
        Assert.Contains("[0:a:1]aresample=async=1:first_pts=0,pan=stereo|c0=c0|c1=c0,", filter);
        Assert.DoesNotContain("[0:a:0]aresample=async=1:first_pts=0,pan", filter);
        Assert.DoesNotContain("[0:a:2]aresample=async=1:first_pts=0,pan", filter);
        Assert.DoesNotContain("channel_layouts=mono", filter);
    }
    [Fact]
    public void MixingNeedsAtLeastTwoTracks() =>
        Assert.Throws<ArgumentException>(() => AudioTrackMixer.BuildArguments("clip.mkv", AudioTrackMix.Single(0, 2), "out.mkv"));

    [Theory]
    [InlineData("[matroska @ 0] Subtitle codec mov_text (94213) is not supported.", true)]
    [InlineData("Could not write header (incorrect codec parameters ?)", true)]
    [InlineData("Invalid data found when processing input", false)]
    public void RetriesWithoutSubtitlesOnlyForSubtitleErrors(string error, bool retry) =>
        Assert.Equal(retry, AudioTrackMixer.IsSubtitleFailure(error));

    [Theory]
    [InlineData(".mkv", "srt")]
    [InlineData(".mp4", "mov_text")]
    public async Task PlaybackCopyKeepsVideoAndSubtitlesAndSumsTheCheckedTracks(string extension, string subtitleCodec)
    {
        var source = await CreateThreeTrackVideoAsync(extension, subtitleCodec);
        string? mixed = null;
        try
        {
            var progress = new List<double>();
            mixed = await new AudioTrackMixer(_tools).MixAsync(source, AudioTrackMix.Of([0, 1], 3), TimeSpan.FromSeconds(4),
                new SynchronousProgress(progress.Add), CancellationToken.None);

            Assert.StartsWith(AudioTrackMixer.CacheDirectory, mixed);
            Assert.Equal(1, progress[^1]);
            var streams = await StreamTypesAsync(mixed);
            Assert.Equal(["video", "audio", "subtitle"], streams);
            Assert.InRange((await new FFmpegExporter(_tools).ProbeAsync(mixed, CancellationToken.None)).Duration.TotalSeconds, 3.9, 4.2);
            // Two equal-level tones summed are about 3 dB louder than either alone.
            var single = await MeanVolumeAsync(source, "0:a:0");
            var sum = await MeanVolumeAsync(mixed, "0:a:0");
            Assert.InRange(sum - single, 2, 4);
            Assert.Empty(Directory.EnumerateFiles(AudioTrackMixer.CacheDirectory, "*.partial"));
        }
        finally { AudioTrackMixer.TryDelete(mixed); }
    }

    [Fact]
    public async Task CancellingAMixLeavesNoFilesBehind()
    {
        var source = await CreateThreeTrackVideoAsync(".mkv", "srt");
        var before = Directory.Exists(AudioTrackMixer.CacheDirectory)
            ? Directory.GetFiles(AudioTrackMixer.CacheDirectory).ToHashSet() : [];
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new AudioTrackMixer(_tools).MixAsync(
            source, AudioTrackMix.Of([0, 1], 3), TimeSpan.FromSeconds(4), null, cancellation.Token));
        Assert.DoesNotContain(Directory.GetFiles(AudioTrackMixer.CacheDirectory), file => !before.Contains(file));
    }

    [Theory]
    [InlineData(".mkv", "srt", "flac")]
    [InlineData(".mp4", "mov_text", "aac")]
    public async Task FastCopyAddsTheMixAsTheDefaultTrackAndKeepsTheOriginals(string extension, string subtitleCodec, string mixCodec)
    {
        var source = await CreateThreeTrackVideoAsync(extension, subtitleCodec);
        var output = Path.Combine(_directory, "fast-mix" + extension);
        await new FFmpegExporter(_tools).ExportAsync(
            new TrimRequest(source, output, new(TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(3)), TrimMode.FastCopy)
            {
                AudioMix = AudioTrackMix.Of([0, 1], 3)
            }, null, CancellationToken.None);

        Assert.Equal(["video", "audio", "audio", "audio", "audio", "subtitle"], await StreamTypesAsync(output));
        var json = await RunAsync(_tools.FFprobe, ["-v", "error", "-select_streams", "a", "-show_entries",
            "stream=codec_name:stream_disposition=default:stream_tags=title,handler_name", "-of", "json", output]);
        using var document = JsonDocument.Parse(json);
        var audio = document.RootElement.GetProperty("streams").EnumerateArray().ToArray();
        Assert.Equal(mixCodec, audio[0].GetProperty("codec_name").GetString());
        Assert.Equal("Mix of tracks 1 + 2", audio[0].GetProperty("tags").EnumerateObject()
            .First(tag => tag.Name.Equals("title", StringComparison.OrdinalIgnoreCase) || tag.Name == "handler_name").Value.GetString());
        Assert.Equal([1, 0, 0, 0], audio.Select(stream => stream.GetProperty("disposition").GetProperty("default").GetInt32()));
        Assert.All(audio.Skip(1), stream => Assert.Equal("aac", stream.GetProperty("codec_name").GetString()));
        var single = await MeanVolumeAsync(source, "0:a:0");
        var sum = await MeanVolumeAsync(output, "0:a:0");
        Assert.InRange(sum - single, 2, 4);
    }

    [Fact]
    public void FastCopyWithoutAMixStillCopiesEverything()
    {
        var arguments = FFmpegExporter.BuildArguments(new TrimRequest("clip.mkv", "out.mkv",
            new(TimeSpan.Zero, TimeSpan.FromSeconds(1)), TrimMode.FastCopy) { AudioMix = AudioTrackMix.Single(1, 2) }, "out.mkv");
        Assert.DoesNotContain("-filter_complex", arguments);
        Assert.Equal(["-map", "0", "-c", "copy"], arguments.SkipWhile(argument => argument != "-map").Take(4));
    }

    [Theory]
    [InlineData("x.webm", "libopus")]
    [InlineData("x.MKV", "flac")]
    [InlineData("x.avi", "libmp3lame")]
    [InlineData("x.mov", "aac")]
    [InlineData("x.mp4", "aac")]
    public void FastCopyMixUsesAnEncoderTheContainerAccepts(string destination, string encoder) =>
        Assert.Equal(encoder, FFmpegExporter.FastCopyMixEncoder(destination));

    [Fact]
    public async Task AccurateExportMixesTheCheckedTracks()
    {
        var source = await CreateThreeTrackVideoAsync(".mkv", "srt");
        var output = Path.Combine(_directory, "mixed-export.mp4");
        await new FFmpegExporter(_tools).ExportAsync(
            new TrimRequest(source, output, new(TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(3)), TrimMode.Accurate)
            {
                AudioTrack = new(0, 3),
                AudioMix = AudioTrackMix.Of([0, 1], 3)
            }, null, CancellationToken.None);

        Assert.Equal(["video", "audio"], await StreamTypesAsync(output));
        var single = await MeanVolumeAsync(source, "0:a:0");
        var sum = await MeanVolumeAsync(output, "0:a:0");
        Assert.InRange(sum - single, 2, 4);
    }

    [Fact]
    public async Task ExportRejectsAMixForADifferentTrackCount()
    {
        var source = await CreateThreeTrackVideoAsync(".mkv", "srt");
        var request = new TrimRequest(source, Path.Combine(_directory, "x.mp4"), new(TimeSpan.Zero, TimeSpan.FromSeconds(1)), TrimMode.Accurate)
        {
            AudioMix = AudioTrackMix.Of([0, 1], 2)
        };
        await Assert.ThrowsAsync<InvalidDataException>(() => new FFmpegExporter(_tools).ExportAsync(request, null, CancellationToken.None));
    }

    private async Task<string> CreateThreeTrackVideoAsync(string extension, string subtitleCodec)
    {
        var subtitles = Path.Combine(_directory, "captions.srt");
        await File.WriteAllTextAsync(subtitles, "1\n00:00:00,500 --> 00:00:03,000\nHello\n");
        var source = Path.Combine(_directory, "three tracks ü" + extension);
        if (File.Exists(source)) return source;
        await RunAsync(_tools.FFmpeg, ["-v", "error", "-f", "lavfi", "-i", "testsrc2=size=160x90:rate=25:duration=4",
            "-f", "lavfi", "-i", "sine=frequency=440:duration=4", "-f", "lavfi", "-i", "sine=frequency=1000:duration=4",
            "-f", "lavfi", "-i", "anullsrc=cl=stereo:r=48000:d=4", "-i", subtitles,
            "-map", "0", "-map", "1", "-map", "2", "-map", "3", "-map", "4",
            "-c:v", "libx264", "-c:a", "aac", "-b:a", "192k", "-c:s", subtitleCodec, source]);
        return source;
    }

    private async Task<string[]> StreamTypesAsync(string path)
    {
        var json = await RunAsync(_tools.FFprobe, ["-v", "error", "-show_entries", "stream=codec_type", "-of", "json", path]);
        using var document = JsonDocument.Parse(json);
        return document.RootElement.GetProperty("streams").EnumerateArray()
            .Select(stream => stream.GetProperty("codec_type").GetString()!).ToArray();
    }

    private async Task<double> MeanVolumeAsync(string path, string stream)
    {
        var log = await RunAsync(_tools.FFmpeg, ["-hide_banner", "-nostats", "-i", path, "-map", stream, "-af", "volumedetect", "-f", "null", "-"], stderr: true);
        return double.Parse(MeanVolume().Match(log).Groups[1].Value, CultureInfo.InvariantCulture);
    }

    [GeneratedRegex(@"mean_volume: (-?[\d.]+) dB")]
    private static partial Regex MeanVolume();

    private static async Task<string> RunAsync(string executable, IEnumerable<string> arguments, bool stderr = false)
    {
        var start = new ProcessStartInfo(executable) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var argument in arguments) start.ArgumentList.Add(argument);
        using var process = Process.Start(start)!;
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        Assert.True(process.ExitCode == 0, await error);
        return stderr ? await error : await output;
    }

    private sealed class SynchronousProgress(Action<double> report) : IProgress<double>
    {
        public void Report(double value) => report(value);
    }
}
