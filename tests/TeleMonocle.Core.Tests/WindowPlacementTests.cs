using TeleMonocle.Core;
using Xunit;

namespace TeleMonocle.Core.Tests;

public sealed class WindowPlacementTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "TeleMonocle.PlacementTests", Guid.NewGuid().ToString("N"));
    private string SettingsPath => Path.Combine(_directory, "window.json");

    [Fact]
    public void PlacementRoundTripsAcrossStoreInstances()
    {
        var expected = new WindowPlacement(1200, 750, -1500, 100, true);
        Assert.True(new WindowPlacementStore(SettingsPath).Save(expected));
        Assert.Equal(expected, new WindowPlacementStore(SettingsPath).Load());
    }

    [Theory]
    [InlineData("{broken")]
    [InlineData("{}")]
    [InlineData("{\"Width\":-1,\"Height\":600}")]
    [InlineData("{\"Width\":900,\"Height\":999999999}")]
    public void InvalidSettingsFallBackToDefaultPlacement(string contents)
    {
        Directory.CreateDirectory(_directory);
        File.WriteAllText(SettingsPath, contents);
        Assert.Null(new WindowPlacementStore(SettingsPath).Load());
    }

    [Fact]
    public void MissingSettingsFallBackToDefaultPlacement() => Assert.Null(new WindowPlacementStore(SettingsPath).Load());

    [Fact]
    public void UnwritableSettingsDoNotCrashTheApplication()
    {
        Directory.CreateDirectory(_directory);
        File.WriteAllText(SettingsPath, "directory is blocked by this file");
        Assert.False(new WindowPlacementStore(Path.Combine(SettingsPath, "window.json")).Save(new(1000, 700, 0, 0)));
    }

    [Fact]
    public async Task ConcurrentInstancesWriteCompleteSettingsWithoutSharingTemporaryFiles()
    {
        var placements = Enumerable.Range(0, 24).Select(index => new WindowPlacement(1000 + index, 700, index * 10, 100)).ToArray();
        var results = await Task.WhenAll(placements.Select(placement => Task.Run(() => new WindowPlacementStore(SettingsPath).Save(placement))));
        Assert.All(results, Assert.True);
        Assert.Contains(new WindowPlacementStore(SettingsPath).Load(), placements);
        Assert.Empty(Directory.GetFiles(_directory, "*.tmp"));
    }

    [Fact]
    public void DisconnectedMonitorCoordinatesAreClampedToAnAvailableDisplay()
    {
        var actual = new WindowPlacement(1200, 700, 8000, -5000).FitToDisplay(new(0, 0, 1920, 1040, 1));
        Assert.Equal(new WindowPlacement(1200, 700, 720, 0), actual);
    }

    [Fact]
    public void NegativeCoordinatesOnASecondMonitorRemainValid()
    {
        var expected = new WindowPlacement(1000, 700, -1800, 100);
        Assert.Equal(expected, expected.FitToDisplay(new(-1920, 0, 1920, 1040, 1)));
    }

    [Fact]
    public void HighDpiAndSmallDisplaysKeepTheWindowWithinTheWorkArea()
    {
        var actual = new WindowPlacement(1400, 1000, 5000, 5000, true).FitToDisplay(new(0, 0, 1280, 960, 2), frameWidth: 8, frameHeight: 32);
        Assert.Equal(new WindowPlacement(632, 448, 0, 0, true), actual);
    }

    [Theory]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(0)]
    public void InvalidDimensionsAreNeverWritten(double width)
    {
        Assert.False(new WindowPlacementStore(SettingsPath).Save(new(width, 700, 0, 0)));
        Assert.False(File.Exists(SettingsPath));
    }

    public void Dispose()
    {
        if (Directory.Exists(_directory)) Directory.Delete(_directory, recursive: true);
    }
}
