using TeleMonocle.Core;
using Xunit;

namespace TeleMonocle.Core.Tests;

public sealed class PlayerPreferencesTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "TeleMonocle.PreferencesTests", Guid.NewGuid().ToString("N"));
    private string SettingsPath => Path.Combine(_directory, "preferences.json");
    private PlayerPreferencesStore Store => new(SettingsPath);

    [Fact]
    public void MissingPreferencesUseTheExistingDefaults() => Assert.Equal(new PlayerPreferences(75, ThemePreference.Dark), Store.Load());

    [Theory]
    [InlineData(0)]
    [InlineData(400)]
    public void VolumeAndThemeRoundTrip(int volume)
    {
        Assert.True(Store.Update(volume, ThemePreference.Light));
        Assert.Equal(new PlayerPreferences(volume, ThemePreference.Light), Store.Load());
    }

    [Fact]
    public void AnUnchangedInstanceDoesNotCreateOrReplacePreferences()
    {
        Assert.True(Store.Update());
        Assert.False(File.Exists(SettingsPath));
        Assert.True(Store.Update(30, ThemePreference.System));
        Assert.True(new PlayerPreferencesStore(SettingsPath).Update());
        Assert.Equal(new PlayerPreferences(30, ThemePreference.System), Store.Load());
    }

    [Fact]
    public async Task ConcurrentInstancesMergeDifferentPreferences()
    {
        var results = await Task.WhenAll(Enumerable.Range(0, 24).Select(index => Task.Run(() =>
            index % 2 == 0 ? Store.Update(volume: 27) : Store.Update(theme: ThemePreference.Light))));
        Assert.All(results, Assert.True);
        Assert.Equal(new PlayerPreferences(27, ThemePreference.Light), Store.Load());
        Assert.Empty(Directory.GetFiles(_directory, "*.tmp"));
    }

    [Theory]
    [InlineData("not json", 75, ThemePreference.Dark)]
    [InlineData("{}", 75, ThemePreference.Dark)]
    [InlineData("{\"Volume\":999,\"Theme\":99}", 400, ThemePreference.Dark)]
    [InlineData("{\"Volume\":-20,\"Theme\":2}", 0, ThemePreference.System)]
    public void InvalidPreferencesFallBackOrNormalize(string json, int volume, ThemePreference theme)
    {
        Directory.CreateDirectory(_directory);
        File.WriteAllText(SettingsPath, json);
        Assert.Equal(new PlayerPreferences(volume, theme), Store.Load());
    }

    [Fact]
    public void OversizedSettingsAreIgnored()
    {
        Directory.CreateDirectory(_directory);
        File.WriteAllText(SettingsPath, new string(' ', 65_537));
        Assert.Equal(new PlayerPreferences(), Store.Load());
    }

    [Fact]
    public void InvalidUpdatesDoNotReplaceSavedPreferences()
    {
        Assert.True(Store.Update(50, ThemePreference.Light));
        Assert.False(Store.Update(-1));
        Assert.False(Store.Update(401));
        Assert.False(Store.Update(theme: (ThemePreference)99));
        Assert.Equal(new PlayerPreferences(50, ThemePreference.Light), Store.Load());
    }

    [Fact]
    public void AContendedSettingsFileFailsGracefullyAndCanBeSavedAgain()
    {
        Directory.CreateDirectory(_directory);
        using (var held = new FileStream(SettingsPath + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
            Assert.False(Store.Update(20));
        Assert.True(Store.Update(20));
        Assert.Equal(20, Store.Load().Volume);
    }

    [Fact]
    public void UnwritablePreferencesDoNotCrash()
    {
        Directory.CreateDirectory(_directory);
        File.WriteAllText(SettingsPath, "blocked directory");
        Assert.False(new PlayerPreferencesStore(Path.Combine(SettingsPath, "preferences.json")).Update(20));
    }

    public void Dispose()
    {
        if (Directory.Exists(_directory)) Directory.Delete(_directory, recursive: true);
    }
}
