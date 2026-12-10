using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Styling;
using TeleMonocle.Core;
using Xunit;

namespace TeleMonocle.Desktop.Tests;

public sealed class PlayerPreferencesTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "TeleMonocle.WindowPreferencesTests", Guid.NewGuid().ToString("N"));
    private PlayerPreferencesStore Store => new(Path.Combine(_directory, "preferences.json"));

    [AvaloniaFact]
    public void BothVolumeSlidersSupportTheFullRange()
    {
        var window = new MainWindow();
        try
        {
            foreach (var name in new[] { "SettingsVolumeSlider", "VolumeSlider" })
            {
                var slider = Assert.IsType<Slider>(window.FindControl<Slider>(name));
                Assert.Equal(0, slider.Minimum);
                Assert.Equal(400, slider.Maximum);
            }
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void PreferencesAreAppliedBeforeTheWindowOpens()
    {
        Assert.True(Store.Update(0, ThemePreference.Light));
        var model = new MainViewModel();
        var window = CreateWindow(model);
        try
        {
            Assert.Equal(0, model.Volume);
            Assert.Equal((int)ThemePreference.Light, model.ThemeIndex);
            Assert.Equal(ThemeVariant.Light, window.RequestedThemeVariant);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void DifferentWindowsKeepIndependentThemesAndVolumes()
    {
        var firstModel = new MainViewModel();
        var secondModel = new MainViewModel();
        var first = CreateWindow(firstModel);
        var second = CreateWindow(secondModel);
        try
        {
            first.Show();
            second.Show();
            firstModel.ThemeIndex = (int)ThemePreference.Light;
            firstModel.Volume = 0;
            Assert.Equal(ThemeVariant.Light, first.RequestedThemeVariant);
            Assert.Equal(ThemeVariant.Dark, second.RequestedThemeVariant);
            Assert.Equal(75, secondModel.Volume);
            first.Close();
            second.Close();
            Assert.Equal(new PlayerPreferences(0, ThemePreference.Light), Store.Load());
        }
        finally { first.Close(); second.Close(); }
    }

    [AvaloniaFact]
    public void AStaleWindowMergesOnlyItsChangedPreference()
    {
        var model = new MainViewModel();
        var window = CreateWindow(model);
        try
        {
            window.Show();
            model.Volume = 23;
            Assert.True(Store.Update(theme: ThemePreference.Light));
            window.Close();
            Assert.Equal(new PlayerPreferences(23, ThemePreference.Light), Store.Load());
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void SubtitleAppearanceIsSavedAndLoaded()
    {
        var model = new MainViewModel();
        var window = CreateWindow(model);
        try
        {
            window.Show();
            model.SubtitleFont = " Arial ";
            model.SubtitleSizeIndex = (int)SubtitleSize.Large;
            model.BoldSubtitles = true;
            Assert.True(Store.Update(theme: ThemePreference.Light));
            window.Close();
        }
        finally { window.Close(); }

        var reopened = new MainViewModel();
        var next = CreateWindow(reopened);
        try
        {
            Assert.Equal("Arial", reopened.SubtitleFont);
            Assert.Equal((int)SubtitleSize.Large, reopened.SubtitleSizeIndex);
            Assert.True(reopened.BoldSubtitles);
            Assert.Equal((int)ThemePreference.Light, reopened.ThemeIndex);
        }
        finally { next.Close(); }
    }

    [AvaloniaFact]
    public void WindowReuseIsOffByDefaultAndSavedImmediatelyWhenEnabled()
    {
        var model = new MainViewModel();
        var window = CreateWindow(model);
        try
        {
            Assert.False(model.ReuseVideoWindow);
            model.Volume = 23;
            model.ReuseVideoWindow = true;
            Assert.True(Store.Load().ReuseVideoWindow);
            Assert.Equal(75, Store.Load().Volume);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void StartupUpdateCheckIsOffByDefaultAndSavedIndependently()
    {
        var model = new MainViewModel();
        var window = CreateWindow(model);
        try
        {
            Assert.False(model.CheckForUpdatesOnStartup);
            Assert.True(Store.Update(reuseVideoWindow: true));
            model.Volume = 23;
            model.CheckForUpdatesOnStartup = true;
            Assert.True(Store.Load().CheckForUpdatesOnStartup);
            Assert.True(Store.Load().ReuseVideoWindow);
            Assert.Equal(75, Store.Load().Volume);
        }
        finally { window.Close(); }

        var reopened = new MainViewModel();
        var next = CreateWindow(reopened);
        try { Assert.True(reopened.CheckForUpdatesOnStartup); }
        finally { next.Close(); }
    }

    [AvaloniaFact]
    public void SystemThemeUsesThePlatformPreference()
    {
        var model = new MainViewModel();
        var window = CreateWindow(model);
        try
        {
            window.Show();
            model.ThemeIndex = (int)ThemePreference.System;
            Assert.Equal(ThemeVariant.Default, window.RequestedThemeVariant);
            window.Close();
            Assert.Equal(ThemePreference.System, Store.Load().Theme);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void ACancelledCloseDoesNotWritePreferences()
    {
        var model = new MainViewModel();
        var window = CreateWindow(model);
        EventHandler<WindowClosingEventArgs> cancel = (_, args) => args.Cancel = true;
        try
        {
            window.Show();
            model.Volume = 0;
            window.Closing += cancel;
            window.Close();
            Assert.Equal(75, Store.Load().Volume);
            window.Closing -= cancel;
            window.Close();
            Assert.Equal(0, Store.Load().Volume);
        }
        finally { window.Closing -= cancel; window.Close(); }
    }

    private Window CreateWindow(MainViewModel model)
    {
        var window = new Window { Width = 900, Height = 600 };
        PlayerPreferencesPersistence.Attach(window, model, Store);
        return window;
    }

    public void Dispose()
    {
        if (Directory.Exists(_directory)) Directory.Delete(_directory, recursive: true);
    }
}
