using TeleMonocle.Core;
using Xunit;

namespace TeleMonocle.Core.Tests;

public sealed class MediaTests
{
    [Theory]
    [InlineData("holiday.JPEG", MediaKind.Image)]
    [InlineData("clip.MOV", MediaKind.Video)]
    [InlineData("music.flac", MediaKind.Audio)]
    [InlineData("document.pdf", null)]
    public void ClassifiesMediaCaseInsensitively(string path, MediaKind? expected) => Assert.Equal(expected, MediaFile.Classify(path));

    [Theory]
    [InlineData(-1, 2)]
    [InlineData(2, 2)]
    [InlineData(3, 2)]
    [InlineData(1, 11)]
    public void RejectsInvalidTrimBoundaries(double start, double end) => Assert.Throws<ArgumentException>(() =>
        new TrimRange(TimeSpan.FromSeconds(start), TimeSpan.FromSeconds(end)).Validate(TimeSpan.FromSeconds(10)));

    [Fact]
    public void RejectsSourceOverwrite()
    {
        var source = Path.GetFullPath("clip.mp4");
        Assert.Throws<ArgumentException>(() => new TrimRequest(source, source, Range, TrimMode.Accurate).Validate(TimeSpan.FromSeconds(10)));
    }

    [Fact]
    public void RejectsFastCopyToDifferentContainer() => Assert.Throws<ArgumentException>(() =>
        new TrimRequest("clip.mp4", "clip.webm", Range, TrimMode.FastCopy).Validate(TimeSpan.FromSeconds(10)));

    [Theory]
    [InlineData("1.125", 1.125)]
    [InlineData("00:01:30.500", 90.5)]
    [InlineData("1.01:00:00.000", 90000)]
    public void ParsesPreciseAndLongTimestamps(string text, double expected) => Assert.Equal(expected, MediaTime.Parse(text).TotalSeconds);

    [Fact]
    public void LongTimestampsRoundTrip() => Assert.Equal(TimeSpan.FromHours(26), MediaTime.Parse(MediaTime.Format(TimeSpan.FromHours(26))));

    [Theory]
    [InlineData("NaN")]
    [InlineData("Infinity")]
    [InlineData("garbage")]
    [InlineData("1e99")]
    public void RejectsInvalidTimestamps(string text) => Assert.Throws<ArgumentException>(() => MediaTime.Parse(text));

    private static TrimRange Range => new(TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(3));
}
