using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using TeleMonocle.Core;
using TeleMonocle.Media;
using Xunit;

namespace TeleMonocle.IntegrationTests;

public sealed class ExporterTests : IAsyncLifetime
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "TeleMonocle.Tests", Guid.NewGuid().ToString("N"));
    private MediaTools _tools = null!;
    private FFmpegExporter _exporter = null!;
    private NativePlaybackEngine? _nativeEngine;
    private string Source => Path.Combine(_directory, "source ü with spaces.mp4");

    public async Task InitializeAsync()
    {
        _tools = MediaTools.Discover();
        _exporter = new(_tools);
        Directory.CreateDirectory(_directory);
        await RunAsync(_tools.FFmpeg, ["-v", "error", "-f", "lavfi", "-i", "testsrc2=size=320x180:rate=25:duration=6", "-f", "lavfi", "-i", "sine=frequency=440:duration=6", "-c:v", "libx264", "-g", "50", "-c:a", "aac", "-shortest", Source]);
    }

    public async Task DisposeAsync()
    {
        if (_nativeEngine is not null) await _nativeEngine.DisposeAsync();
        Directory.Delete(_directory, recursive: true);
    }

    private NativePlayback CreatePlayback() => (_nativeEngine ??= new NativePlaybackEngine()).CreateSession();

    [Theory]
    [InlineData(".mp4")]
    [InlineData(".webm")]
    public async Task CropExportUsesDisplayedOrientationAndPreservesExactDimensions(string extension)
    {
        var source = Path.Combine(_directory, "rotated-crop.mp4");
        await RunAsync(_tools.FFmpeg, ["-v", "error", "-display_rotation:v:0", "90", "-i", Source, "-c", "copy", source]);
        var output = Path.Combine(_directory, "cropped" + extension);
        var range = new TrimRange(TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(3));
        await _exporter.ExportAsync(new(source, output, range, TrimMode.Accurate)
        {
            Crop = new(151, 271, CropAnchor.BottomRight)
        }, null, CancellationToken.None);
        Assert.Equal((151, 271, 0), await VideoDetailsAsync(output));
        var probe = await _exporter.ProbeAsync(output, CancellationToken.None);
        Assert.True(probe.HasAudio);
        Assert.InRange(probe.Duration.TotalSeconds, 1.9, 2.1);
        await AssertDecodesAsync(output);
    }

    [Fact]
    public async Task PositionedCropExportsAnOffCenterRegionOfAnUltrawideVideo()
    {
        var source = Path.Combine(_directory, "ultrawide.mp4");
        await RunAsync(_tools.FFmpeg, ["-v", "error", "-f", "lavfi", "-i", "color=black:size=5120x1440:rate=4:duration=1",
            "-vf", "drawbox=x=1408:y=64:w=2560:h=1280:color=white:t=fill", "-c:v", "libx264", "-threads", "2", source]);
        var output = Path.Combine(_directory, "ultrawide-crop.mp4");
        await _exporter.ExportAsync(new(source, output, new(TimeSpan.Zero, TimeSpan.FromSeconds(1)), TrimMode.Accurate)
        {
            Crop = new(2560, 1280, 1408, 64)
        }, null, CancellationToken.None);

        Assert.Equal((2560, 1280, 0), await VideoDetailsAsync(output));
        var statistics = await RunAsync(_tools.FFmpeg, ["-v", "error", "-i", output,
            "-vf", "signalstats,metadata=print:key=lavfi.signalstats.YMIN:file=-", "-frames:v", "1", "-f", "null", "-"]);
        Assert.Contains("lavfi.signalstats.YMIN=235", statistics);
    }

    [Fact]
    public async Task InvalidCropFailsBeforeCreatingOutput()
    {
        var output = Path.Combine(_directory, "invalid-crop.mp4");
        var request = new TrimRequest(Source, output, new(TimeSpan.Zero, TimeSpan.FromSeconds(2)), TrimMode.Accurate)
        {
            Crop = new(320, 180, 1, 0)
        };
        await Assert.ThrowsAsync<ArgumentException>(() => _exporter.ExportAsync(request, null, CancellationToken.None));
        await Assert.ThrowsAsync<ArgumentException>(() => _exporter.ExportAsync(request with
        {
            Mode = TrimMode.FastCopy,
            Crop = new(160, 90, CropAnchor.Center)
        }, null, CancellationToken.None));
        Assert.False(File.Exists(output));
        Assert.Empty(Directory.GetFiles(_directory, "*.partial*"));
    }

    [Fact]
    public async Task AccurateExportMatchesRangeAndRetainsAudio()
    {
        var originalHash = SHA256.HashData(await File.ReadAllBytesAsync(Source));
        var destination = Path.Combine(_directory, "accurate ü output.mp4");
        var range = new TrimRange(TimeSpan.FromSeconds(1.125), TimeSpan.FromSeconds(3.625));
        await _exporter.ExportAsync(new(Source, destination, range, TrimMode.Accurate), null, CancellationToken.None);
        var probe = await _exporter.ProbeAsync(destination, CancellationToken.None);
        Assert.True(probe.HasVideo && probe.HasAudio);
        Assert.InRange(probe.Duration.TotalSeconds, 2.46, 2.58);
        Assert.Equal(originalHash, SHA256.HashData(await File.ReadAllBytesAsync(Source)));
        var json = await RunAsync(_tools.FFprobe, ["-v", "error", "-show_entries", "stream=codec_type,start_time,duration", "-of", "json", destination]);
        using var document = JsonDocument.Parse(json);
        var streams = document.RootElement.GetProperty("streams").EnumerateArray().ToArray();
        var starts = streams.Select(stream => double.Parse(stream.GetProperty("start_time").GetString()!, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
        Assert.All(starts, time => Assert.InRange(time, 0, .08));
        Assert.InRange(Math.Abs(starts[0] - starts[1]), 0, .04);
        Assert.Empty(Directory.GetFiles(_directory, "*.partial*"));
    }

    [Fact]
    public async Task ExportToSourceEndUsesTheProbedDuration()
    {
        var output = Path.Combine(_directory, "end-of-source.mp4");
        var range = new TrimRange(TimeSpan.FromSeconds(4), TimeSpan.FromSeconds(7));
        await _exporter.ExportAsync(new(Source, output, range, TrimMode.Accurate)
        {
            EndAtSourceDuration = true
        }, null, CancellationToken.None);

        var probe = await _exporter.ProbeAsync(output, CancellationToken.None);
        Assert.InRange(probe.Duration.TotalSeconds, 1.9, 2.1);
    }

    [Fact]
    public async Task FastCopyProducesPlayableVideo()
    {
        var destination = Path.Combine(_directory, "fast.mp4");
        await _exporter.ExportAsync(new(Source, destination, new(TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(4)), TrimMode.FastCopy), null, CancellationToken.None);
        var probe = await _exporter.ProbeAsync(destination, CancellationToken.None);
        Assert.True(probe.HasVideo && probe.HasAudio);
        await RunAsync(_tools.FFmpeg, ["-v", "error", "-i", destination, "-f", "null", "-"]);
    }

    [Fact]
    public async Task ExistingDestinationIsNeverOverwritten()
    {
        var destination = Path.Combine(_directory, "existing.mp4");
        await File.WriteAllTextAsync(destination, "keep me");
        await Assert.ThrowsAsync<IOException>(() => _exporter.ExportAsync(new(Source, destination, new(TimeSpan.Zero, TimeSpan.FromSeconds(2)), TrimMode.Accurate), null, CancellationToken.None));
        Assert.Equal("keep me", await File.ReadAllTextAsync(destination));
    }

    [Fact]
    public async Task CancellationRemovesPartialOutputAndAllowsNextExport()
    {
        var destination = Path.Combine(_directory, "cancelled.webm");
        using var cancellation = new CancellationTokenSource();
        var progress = new CallbackProgress(_ => cancellation.Cancel());
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => _exporter.ExportAsync(new(Source, destination, new(TimeSpan.Zero, TimeSpan.FromSeconds(6)), TrimMode.Accurate), progress, cancellation.Token));
        Assert.False(File.Exists(destination));
        Assert.Empty(Directory.GetFiles(_directory, "*.partial*"));
        await _exporter.ExportAsync(new(Source, Path.Combine(_directory, "retry.mp4"), new(TimeSpan.Zero, TimeSpan.FromSeconds(1)), TrimMode.FastCopy), null, CancellationToken.None);
    }

    [Fact]
    public async Task PlaybackCanOpenAndReleaseNativeMedia()
    {
        await using (var playback = CreatePlayback())
        {
            playback.Player.Volume = 0;
            playback.Open(Source, audioOnly: true);
            var timeout = Stopwatch.StartNew();
            while (!playback.Player.IsPlaying && timeout.Elapsed < TimeSpan.FromSeconds(5)) await Task.Delay(50);
            Assert.True(playback.Player.IsPlaying);
            playback.Player.SetPause(true);
        }
        using var exclusive = new FileStream(Source, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
        Assert.True(exclusive.Length > 0);
    }

    [Fact]
    public async Task EndedVideoCanSeekWhilePausedAndRestartFromTheBeginning()
    {
        using var ended = new SemaphoreSlim(0);
        await using var playback = CreatePlayback();
        var player = playback.Player;
        player.EndReached += (_, _) => ended.Release();
        player.Volume = 0;
        playback.Open(Source, audioOnly: false);

        Assert.True(await ended.WaitAsync(TimeSpan.FromSeconds(10)));
        await playback.RestartVideoAsync(2500, paused: true, rate: 1, audioTrack: null);
        Assert.Equal(LibVLCSharp.Shared.VLCState.Paused, player.State);
        Assert.False(player.IsPlaying);

        Assert.True(player.Play());
        await WaitUntilAsync(() => player.IsPlaying && player.Time is >= 2400 and <= 3900);
        Assert.True(await ended.WaitAsync(TimeSpan.FromSeconds(10)));
        await playback.RestartVideoAsync(0, paused: false, rate: 1, audioTrack: null);
        await WaitUntilAsync(() => player.IsPlaying && player.Time is >= 0 and < 1500);

        static async Task WaitUntilAsync(Func<bool> condition)
        {
            var timeout = Stopwatch.StartNew();
            while (!condition() && timeout.Elapsed < TimeSpan.FromSeconds(2)) await Task.Delay(25);
            Assert.True(condition());
        }
    }

    [Fact]
    public async Task SubtitleTrackCanBeSwitchedAndDisabledAcrossRestarts()
    {
        var subtitles = Path.Combine(_directory, "captions.srt");
        await File.WriteAllTextAsync(subtitles, "1\n00:00:00,000 --> 00:00:05,000\nSample caption\n");
        var source = Path.Combine(_directory, "subtitle-tracks.mkv");
        await RunAsync(_tools.FFmpeg, ["-v", "error", "-i", Source, "-i", subtitles, "-map", "0:v", "-map", "1:s", "-map", "1:s",
            "-c", "copy", "-disposition:s:0", "default", "-disposition:s:1", "0", source]);

        await using var engine = new NativePlaybackEngine("Arial", SubtitleSize.Large, boldSubtitles: true);
        await using var playback = engine.CreateSession();
        var player = playback.Player;
        player.Volume = 0;
        playback.Open(source, audioOnly: false);
        await WaitForAsync(() => player.SpuCount == 3 && player.Spu >= 0);
        var tracks = player.SpuDescription.Where(track => track.Id >= 0).ToArray();
        Assert.Equal(2, tracks.Length);
        Assert.Equal(tracks[0].Id, player.Spu);
        var alternate = tracks[1].Id;
        Assert.True(player.SetSpu(alternate));
        await WaitForAsync(() => player.Spu == alternate);
        Assert.True(player.SetSpu(-1));
        await WaitForAsync(() => player.Spu == -1);

        await playback.RestartVideoAsync(500, paused: false, rate: 1, audioTrack: null, subtitleTrack: alternate);
        await WaitForAsync(() => player.Spu == alternate);
        await playback.RestartVideoAsync(500, paused: false, rate: 1, audioTrack: null, subtitleTrack: -1);
        await WaitForAsync(() => player.IsPlaying && player.SpuCount == 3 && player.Spu == -1);

        player.Stop();
        await using var reopened = engine.CreateSession();
        await reopened.ResumeAsync(source, audioOnly: false, 2500, paused: true, rate: 1.5f, audioTrack: null, subtitleTrack: alternate);
        Assert.Equal(LibVLCSharp.Shared.VLCState.Paused, reopened.Player.State);
        Assert.Equal(1.5f, reopened.Player.Rate);
        await WaitForAsync(() => reopened.Player.Spu == alternate && reopened.Player.Time is >= 2400 and <= 2700);

        static async Task WaitForAsync(Func<bool> condition)
        {
            var timer = Stopwatch.StartNew();
            while (!condition() && timer.Elapsed < TimeSpan.FromSeconds(5)) await Task.Delay(25);
            Assert.True(condition());
        }
    }

    [Fact]
    public async Task MusicPlaybackReportsLocalTagsAndNaturalEnd()
    {
        var source = Path.Combine(_directory, "tagged.flac");
        await RunAsync(_tools.FFmpeg, ["-v", "error", "-i", Source, "-vn", "-t", "1", "-c:a", "flac",
            "-metadata", "title=Queue song", "-metadata", "artist=Test artist", "-metadata", "album=Test album", source]);

        await using var playback = CreatePlayback();
        var ended = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        playback.Player.EndReached += (_, _) => ended.TrySetResult();
        playback.Player.Volume = 0;
        playback.Open(source, audioOnly: true);

        await ended.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal("Queue song", playback.ReadMetadata(LibVLCSharp.Shared.MetadataType.Title));
        Assert.Equal("Test artist", playback.ReadMetadata(LibVLCSharp.Shared.MetadataType.Artist));
        Assert.Equal("Test album", playback.ReadMetadata(LibVLCSharp.Shared.MetadataType.Album));
    }

    [Theory]
    [InlineData(TrimMode.FastCopy)]
    [InlineData(TrimMode.Accurate)]
    public async Task SilentVideoExportsWithoutAddingAudio(TrimMode mode)
    {
        var source = Path.Combine(_directory, "silent.mp4");
        await RunAsync(_tools.FFmpeg, ["-v", "error", "-i", Source, "-an", "-c:v", "copy", source]);
        var output = Path.Combine(_directory, "silent-output.mp4");
        await _exporter.ExportAsync(new(source, output, new(TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(4)), mode), null, CancellationToken.None);
        var probe = await _exporter.ProbeAsync(output, CancellationToken.None);
        Assert.True(probe.HasVideo);
        Assert.False(probe.HasAudio);
        await AssertDecodesAsync(output);
    }

    [Theory]
    [InlineData(TrimMode.FastCopy, 2, 1)]
    [InlineData(TrimMode.Accurate, 1, 0)]
    public async Task MultipleTracksFollowTheChosenExportPolicy(TrimMode mode, int audioTracks, int subtitleTracks)
    {
        var subtitles = Path.Combine(_directory, "captions.srt");
        await File.WriteAllTextAsync(subtitles, "1\n00:00:00,000 --> 00:00:06,000\nSample caption\n");
        var source = Path.Combine(_directory, "multiple-tracks.mkv");
        await RunAsync(_tools.FFmpeg, ["-v", "error", "-i", Source, "-i", subtitles, "-map", "0:v:0", "-map", "0:a:0", "-map", "0:a:0", "-map", "1:s:0", "-c", "copy", source]);
        var output = Path.Combine(_directory, mode == TrimMode.FastCopy ? "tracks-copy.mkv" : "tracks-accurate.mp4");
        await _exporter.ExportAsync(new(source, output, new(TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(4)), mode)
        {
            AudioTrack = mode == TrimMode.FastCopy ? new(1, 2) : null
        }, null, CancellationToken.None);
        var probe = await _exporter.ProbeAsync(output, CancellationToken.None);
        Assert.Equal(audioTracks, probe.AudioStreams);
        Assert.Equal(subtitleTracks, probe.SubtitleStreams);
        await AssertDecodesAsync(output);
    }

    [Theory]
    [InlineData(".mp4")]
    [InlineData(".mkv")]
    public async Task AccurateTrimExportsTheAudioTrackSelectedInPlayback(string extension)
    {
        var source = Path.Combine(_directory, "selectable" + extension);
        var arguments = new List<string> { "-v", "error", "-i", Source, "-f", "lavfi", "-i",
            "anullsrc=cl=stereo:r=48000:d=6", "-map", "0:v:0", "-map", "0:a:0", "-map", "1:a:0",
            "-c:v", "copy", "-c:a", "aac" };
        if (extension == ".mp4")
            arguments.AddRange(["-streamid", "0:17", "-streamid", "1:42", "-streamid", "2:9", "-use_stream_ids_as_track_ids", "1"]);
        arguments.Add(source);
        await RunAsync(_tools.FFmpeg, arguments);

        await using var playback = CreatePlayback();
        playback.Player.Volume = 0;
        playback.Open(source, audioOnly: true);
        var timeout = Stopwatch.StartNew();
        while (playback.Player.AudioTrackCount < 3 && timeout.Elapsed < TimeSpan.FromSeconds(5))
            await Task.Delay(25);
        var tracks = playback.Player.AudioTrackDescription.Where(track => track.Id >= 0).ToArray();
        Assert.Equal(2, tracks.Length);
        Assert.True(playback.Player.SetAudioTrack(tracks[1].Id));
        timeout.Restart();
        while (playback.Player.AudioTrack != tracks[1].Id && timeout.Elapsed < TimeSpan.FromSeconds(5))
            await Task.Delay(25);
        Assert.Equal(tracks[1].Id, playback.Player.AudioTrack);

        var output = Path.Combine(_directory, "selected.mp4");
        var request = new TrimRequest(source, output, new(TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(4)), TrimMode.Accurate)
        {
            AudioTrack = new(1, tracks.Length)
        };
        await _exporter.ExportAsync(request, null, CancellationToken.None);
        var json = await RunAsync(_tools.FFprobe, ["-v", "error", "-select_streams", "a", "-show_entries", "stream=channels", "-of", "json", output]);
        using var document = JsonDocument.Parse(json);
        var audio = Assert.Single(document.RootElement.GetProperty("streams").EnumerateArray());
        Assert.Equal(2, audio.GetProperty("channels").GetInt32());
    }

    [Theory]
    [InlineData(TrimMode.FastCopy)]
    [InlineData(TrimMode.Accurate)]
    public async Task PhoneRotationSurvivesExportWithoutDoubleRotation(TrimMode mode)
    {
        var source = Path.Combine(_directory, "rotated.mp4");
        await RunAsync(_tools.FFmpeg, ["-v", "error", "-display_rotation:v:0", "90", "-i", Source, "-c", "copy", source]);
        var sourceVideo = await VideoDetailsAsync(source);
        Assert.Equal(90, Math.Abs(sourceVideo.Rotation));
        var output = Path.Combine(_directory, "rotated-output.mp4");
        await _exporter.ExportAsync(new(source, output, new(TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(4)), mode), null, CancellationToken.None);
        var video = await VideoDetailsAsync(output);
        if (mode == TrimMode.FastCopy)
        {
            Assert.Equal((320, 180, sourceVideo.Rotation), video);
        }
        else
        {
            Assert.Equal((180, 320, 0), video);
        }
        await AssertDecodesAsync(output);
    }

    [Fact]
    public async Task AccurateExportPreservesVariableFrameTiming()
    {
        var source = Path.Combine(_directory, "variable-frame-rate.mp4");
        await RunAsync(_tools.FFmpeg, ["-v", "error", "-i", Source, "-vf", "select='if(lt(t,3),not(mod(n,2)),1)'", "-fps_mode:v", "vfr", "-c:v", "libx264", "-c:a", "copy", source]);
        var range = new TrimRange(TimeSpan.FromSeconds(1.125), TimeSpan.FromSeconds(4.625));
        var sourceTimes = await FrameTimesAsync(source);
        var expected = sourceTimes.Where(time => time >= range.Start.TotalSeconds && time < range.End.TotalSeconds).ToArray();
        var output = Path.Combine(_directory, "variable-output.mp4");
        await _exporter.ExportAsync(new(source, output, range, TrimMode.Accurate), null, CancellationToken.None);
        var actual = await FrameTimesAsync(output);
        Assert.InRange(actual.Length, expected.Length - 1, expected.Length + 1);
        var intervals = actual.Zip(actual.Skip(1), (left, right) => right - left).ToArray();
        Assert.Contains(intervals, interval => interval > .07 && interval < .09);
        Assert.Contains(intervals, interval => interval > .03 && interval < .05);
        var probe = await _exporter.ProbeAsync(output, CancellationToken.None);
        Assert.InRange(probe.Duration.TotalSeconds, 3.40, 3.62);
        await AssertDecodesAsync(output);
    }

    [Fact]
    public async Task NonZeroStartTimestampDoesNotInflateDurationOrShiftTheTrim()
    {
        var source = Path.Combine(_directory, "starts-at-ten-seconds.mp4");
        await RunAsync(_tools.FFmpeg, ["-v", "error", "-i", Source, "-c", "copy", "-output_ts_offset", "10", source]);
        var input = await _exporter.ProbeAsync(source, CancellationToken.None);
        Assert.InRange(input.Duration.TotalSeconds, 5.9, 6.1);
        var output = Path.Combine(_directory, "offset-output.mp4");
        await _exporter.ExportAsync(new(source, output, new(TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(3)), TrimMode.Accurate), null, CancellationToken.None);
        var probe = await _exporter.ProbeAsync(output, CancellationToken.None);
        Assert.InRange(probe.Duration.TotalSeconds, 1.94, 2.08);
        var times = await FrameTimesAsync(output);
        Assert.InRange(times[0], 0, .08);
        await AssertDecodesAsync(output);
    }

    [Fact]
    public async Task HdrTaggedVideoIsRejectedForAccurateExportAndPreservedByCopy()
    {
        var source = Path.Combine(_directory, "pq-tagged.mp4");
        // Synthetic colour tags exercise policy; these pixels are not an HDR fidelity fixture.
        await RunAsync(_tools.FFmpeg, ["-v", "error", "-i", Source, "-c", "copy", "-bsf:v", "h264_metadata=colour_primaries=9:transfer_characteristics=16:matrix_coefficients=9", source]);
        Assert.True((await _exporter.ProbeAsync(source, CancellationToken.None)).IsHdr);
        var output = Path.Combine(_directory, "hdr-output.mp4");
        var range = new TrimRange(TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(4));
        await Assert.ThrowsAsync<NotSupportedException>(() => _exporter.ExportAsync(new(source, output, range, TrimMode.Accurate), null, CancellationToken.None));
        Assert.False(File.Exists(output));
        Assert.Empty(Directory.GetFiles(_directory, "*.partial*"));
        await _exporter.ExportAsync(new(source, output, range, TrimMode.FastCopy), null, CancellationToken.None);
        Assert.True((await _exporter.ProbeAsync(output, CancellationToken.None)).IsHdr);
    }

    [Fact]
    public async Task ASecondExportIsRejectedWhileCancellationStillCleansUpTheFirst()
    {
        var firstPath = Path.Combine(_directory, "first.webm");
        var secondPath = Path.Combine(_directory, "second.mp4");
        var range = new TrimRange(TimeSpan.Zero, TimeSpan.FromSeconds(6));
        using var cancellation = new CancellationTokenSource();
        Task? second = null;
        var progress = new CallbackProgress(_ =>
        {
            second ??= _exporter.ExportAsync(new(Source, secondPath, range, TrimMode.FastCopy), null, CancellationToken.None);
            cancellation.Cancel();
        });
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => _exporter.ExportAsync(new(Source, firstPath, range, TrimMode.Accurate), progress, cancellation.Token));
        Assert.NotNull(second);
        await Assert.ThrowsAsync<InvalidOperationException>(() => second);
        Assert.False(File.Exists(firstPath));
        Assert.False(File.Exists(secondPath));
        Assert.Empty(Directory.GetFiles(_directory, "*.partial*"));
    }

    [Fact]
    public async Task CorruptVideoFailsWithoutPublishingOrLockingFiles()
    {
        var source = Path.Combine(_directory, "corrupt.mp4");
        await File.WriteAllTextAsync(source, "not an MP4 file");
        var output = Path.Combine(_directory, "corrupt-output.mp4");
        await Assert.ThrowsAsync<InvalidOperationException>(() => _exporter.ExportAsync(new(source, output, new(TimeSpan.Zero, TimeSpan.FromSeconds(1)), TrimMode.Accurate), null, CancellationToken.None));
        Assert.False(File.Exists(output));
        Assert.Empty(Directory.GetFiles(_directory, "*.partial*"));
        using var exclusive = new FileStream(source, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
    }

    [Fact]
    public async Task RepeatedNativePlaybackReleasesFilesAndKeepsHandleCountBounded()
    {
        var handlesAfterWarmup = 0;
        var counts = new List<int>();
        // A one-handle-per-session leak stays below the limit in the original 13-session check.
        for (var iteration = 0; iteration < 113; iteration++)
        {
            await using (var playback = CreatePlayback())
            {
                playback.Player.Volume = 0;
                playback.Open(Source, audioOnly: true);
                var timeout = Stopwatch.StartNew();
                while (!playback.Player.IsPlaying && timeout.Elapsed < TimeSpan.FromSeconds(5)) await Task.Delay(25);
                Assert.True(playback.Player.IsPlaying);
            }
            using var exclusive = new FileStream(Source, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            if (OperatingSystem.IsWindows())
            {
                using var snapshot = Process.GetCurrentProcess();
                counts.Add(snapshot.HandleCount);
            }
            if (OperatingSystem.IsWindows() && iteration == 12)
            {
                using var process = Process.GetCurrentProcess();
                handlesAfterWarmup = process.HandleCount;
            }
        }
        if (OperatingSystem.IsWindows())
        {
            await Task.Delay(1000);
            using var process = Process.GetCurrentProcess();
            Assert.True(process.HandleCount - handlesAfterWarmup < 32,
                $"Native session handles after warm-up: {string.Join(", ", counts)}; settled: {process.HandleCount}.");
        }
    }

    private Task<string> AssertDecodesAsync(string path) => RunAsync(_tools.FFmpeg, ["-v", "error", "-xerror", "-i", path, "-f", "null", "-"]);


    private async Task<double[]> FrameTimesAsync(string path)
    {
        var json = await RunAsync(_tools.FFprobe, ["-v", "error", "-select_streams", "v:0", "-show_frames", "-show_entries", "frame=best_effort_timestamp_time", "-of", "json", path]);
        using var document = JsonDocument.Parse(json);
        return document.RootElement.GetProperty("frames").EnumerateArray()
            .Select(frame => double.Parse(frame.GetProperty("best_effort_timestamp_time").GetString()!, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
    }

    private async Task<(int Width, int Height, int Rotation)> VideoDetailsAsync(string path)
    {
        var json = await RunAsync(_tools.FFprobe, ["-v", "error", "-select_streams", "v:0", "-show_entries", "stream=width,height:stream_side_data=rotation", "-of", "json", path]);
        using var document = JsonDocument.Parse(json);
        var stream = document.RootElement.GetProperty("streams")[0];
        var rotation = stream.TryGetProperty("side_data_list", out var sideData)
            ? sideData.EnumerateArray().Where(data => data.TryGetProperty("rotation", out _)).Select(data => data.GetProperty("rotation").GetInt32()).FirstOrDefault() : 0;
        return (stream.GetProperty("width").GetInt32(), stream.GetProperty("height").GetInt32(), rotation);
    }

    private sealed class CallbackProgress(Action<double> callback) : IProgress<double>
    {
        public void Report(double value) => callback(value);
    }

    private static async Task<string> RunAsync(string executable, IEnumerable<string> arguments)
    {
        var start = new ProcessStartInfo(executable) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var argument in arguments) start.ArgumentList.Add(argument);
        using var process = Process.Start(start)!;
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        Assert.True(process.ExitCode == 0, await error);
        return await output;
    }
}
