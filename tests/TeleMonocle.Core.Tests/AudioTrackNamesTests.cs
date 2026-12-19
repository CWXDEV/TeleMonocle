using TeleMonocle.Core;
using Xunit;

namespace TeleMonocle.Core.Tests;

public sealed class AudioTrackNamesTests
{
    [Theory]
    [InlineData(0, "Track 1", "Track 1")]
    [InlineData(1, "Track 2", "Track 2")]
    [InlineData(1, "track 7", "Track 2")]
    [InlineData(0, null, "Track 1")]
    [InlineData(0, "  ", "Track 1")]
    [InlineData(1, "Track 2 - [English]", "Track 2 (English)")]
    [InlineData(0, "Game", "Track 1 · Game")]
    [InlineData(1, "Mic - [English]", "Track 2 · Mic (English)")]
    [InlineData(2, "Director - Commentary - [French]", "Track 3 · Director - Commentary (French)")]
    [InlineData(0, "Track 1 - []", "Track 1")]
    public void NamesEachTrackOnceWithItsRealTitleAndLanguage(int index, string? description, string expected) =>
        Assert.Equal(expected, AudioTrackNames.Label(index, description));

    [Fact]
    public void SummarisesTheCheckedTracks()
    {
        Assert.Equal("Audio", AudioTrackNames.Summary(null));
        Assert.Equal("Track 2", AudioTrackNames.Summary(AudioTrackMix.Single(1, 3)));
        Assert.Equal("Tracks 1 + 3", AudioTrackNames.Summary(AudioTrackMix.Of([2, 0], 3)));
    }
}
