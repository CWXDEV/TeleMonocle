using TeleMonocle.Core;
using Xunit;

namespace TeleMonocle.Core.Tests;

public sealed class AudioTrackMixTests
{
    [Fact]
    public void SingleTrackIsNotMixed()
    {
        var mix = AudioTrackMix.Single(1, 3);
        Assert.Equal([1], mix.Tracks);
        Assert.Equal(1, mix.Primary);
        Assert.False(mix.IsMixed);
    }

    [Fact]
    public void CheckingAnotherTrackMixesTracksInFileOrder()
    {
        var mix = AudioTrackMix.Single(2, 3).With(0, enabled: true);
        Assert.Equal([0, 2], mix.Tracks);
        Assert.Equal(0, mix.Primary);
        Assert.True(mix.IsMixed);
    }

    [Fact]
    public void UncheckingATrackRemovesItFromTheMix()
    {
        var mix = AudioTrackMix.Of([0, 1, 2], 3).With(1, enabled: false);
        Assert.Equal([0, 2], mix.Tracks);
    }

    [Fact]
    public void TheLastCheckedTrackCannotBeUnchecked()
    {
        var mix = AudioTrackMix.Single(1, 2);
        Assert.Same(mix, mix.With(1, enabled: false));
    }

    [Theory]
    [InlineData(-1, true)]
    [InlineData(3, true)]
    [InlineData(1, true)]
    [InlineData(0, false)]
    public void IgnoresTogglesThatChangeNothingOrFallOutsideTheFile(int track, bool enabled)
    {
        var mix = AudioTrackMix.Of([1], 3);
        Assert.Same(mix, mix.With(track, enabled));
    }

    [Fact]
    public void OfDropsDuplicatesAndTracksTheFileDoesNotHave()
    {
        Assert.Equal([0, 2], AudioTrackMix.Of([2, 7, 0, 2, -1], 3).Tracks);
        Assert.Equal([0], AudioTrackMix.Of([5], 3).Tracks);
    }

    [Fact]
    public void SingleClampsToTheFilesTracks() => Assert.Equal([2], AudioTrackMix.Single(9, 3).Tracks);

    [Fact]
    public void RejectsFilesWithoutAudioTracks()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => AudioTrackMix.Single(0, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => AudioTrackMix.Of([0], 0));
    }

    [Fact]
    public void MixesWithTheSameTracksAreEqual()
    {
        Assert.Equal(AudioTrackMix.Of([2, 0], 3), AudioTrackMix.Of([0, 2], 3));
        Assert.Equal(AudioTrackMix.Of([2, 0], 3).GetHashCode(), AudioTrackMix.Of([0, 2], 3).GetHashCode());
        Assert.NotEqual(AudioTrackMix.Of([0, 2], 3), AudioTrackMix.Of([0, 2], 4));
        Assert.NotEqual(AudioTrackMix.Of([0, 1], 3), AudioTrackMix.Of([0, 2], 3));
    }
}
