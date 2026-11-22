using System.Diagnostics;
using TeleMonocle.Core;
using Xunit;

namespace TeleMonocle.Core.Tests;

public sealed class PlaybackClockTests
{
    [Fact]
    public void ClockAdvancesBetweenSamplesWithoutJumpingBack()
    {
        var clock = new PlaybackClock();

        Assert.Equal(1_000, clock.Update(1_000, At(0), 1));
        Assert.InRange(clock.Update(1_000, At(50), 1), 1_049, 1_050);
        Assert.InRange(clock.Update(1_000, At(100), 1), 1_099, 1_100);
        Assert.InRange(clock.Update(1_090, At(150), 1), 1_149, 1_150);
    }

    [Fact]
    public void FasterPlaybackUsesItsRateAndStopsAdvancingWhenSamplesStall()
    {
        var clock = new PlaybackClock();
        clock.Update(1_000, At(0), 2);

        Assert.InRange(clock.Update(1_000, At(100), 2), 1_199, 1_200);
        Assert.Equal(1_500, clock.Update(1_000, At(500), 2));
        Assert.Equal(1_500, clock.Update(1_000, At(800), 2));
    }

    [Fact]
    public void ClockUsesActualPositionWhenPausedOrAfterASeek()
    {
        var clock = new PlaybackClock();
        Assert.Equal(0, clock.Update(0, At(0), 1));
        Assert.Equal(0, clock.Update(0, At(100), 1));
        clock.Update(4_000, At(500), 1);
        Assert.Equal(4_100, clock.Update(4_100, At(1_000), 0));

        clock.Reset();
        Assert.Equal(2_000, clock.Update(2_000, At(1_050), 1));
        Assert.Equal(800, clock.Update(800, At(1_100), 1));
    }

    private static long At(long milliseconds) => milliseconds * Stopwatch.Frequency / 1_000;
}
