using TeleMonocle.Desktop.Platforms;
using Xunit;

namespace TeleMonocle.Desktop.Tests;

public sealed class VideoOpenRequestsTests
{
    [Fact]
    public async Task SingleVideoOpenIsDeliveredToTheListeningInstance()
    {
        if (!OperatingSystem.IsWindows()) return;
        var pipe = $"TeleMonocle-open-test-{Guid.NewGuid():N}";
        using var stopping = new CancellationTokenSource();
        var received = new List<string>();
        var listener = VideoOpenRequests.ListenAsync(pipe, (path, _) =>
        {
            received.Add(path);
            return Task.FromResult(path.EndsWith(".mp4", StringComparison.Ordinal));
        }, stopping.Token);
        try
        {
            var video = Path.GetFullPath("新 clip.mp4");
            Assert.True(await VideoOpenRequests.SendAsync(pipe, video));
            Assert.Equal(video, Assert.Single(received));
            Assert.False(await VideoOpenRequests.SendAsync(pipe, "song.flac"));
        }
        finally
        {
            await stopping.CancelAsync();
            await listener;
        }
    }

    [Fact]
    public void DispatchOnlyForwardsSingleVideoLaunches()
    {
        if (!OperatingSystem.IsWindows()) return;
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            var video = Path.Combine(folder.FullName, "clip.mp4");
            var song = Path.Combine(folder.FullName, "song.mp3");
            File.WriteAllBytes(video, []);
            File.WriteAllBytes(song, []);
            Assert.Equal(video, VideoOpenRequests.SingleVideoPath([video]));
            Assert.Equal(video, VideoOpenRequests.SingleVideoPath(["--open-selection", video]));
            Assert.Null(VideoOpenRequests.SingleVideoPath(["--open-selection", video, video]));
            Assert.Null(VideoOpenRequests.SingleVideoPath(["--play-queue", video]));
            Assert.Null(VideoOpenRequests.SingleVideoPath([song]));
        }
        finally { folder.Delete(recursive: true); }
    }
}
