using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;
using TeleMonocle.Core;
using Xunit;

namespace TeleMonocle.Desktop.Tests;

public sealed class PlayerPreferencesTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "TeleMonocle.WindowPreferencesTests", Guid.NewGuid().ToString("N"));
    private PlayerPreferencesStore Store => new(Path.Combine(_directory, "preferences.json"));

    [AvaloniaFact]
    public void PlaybackWheelAndMuteKeepBothVolumeControlsInSync()
    {
        var window = new MainWindow();
        var model = Assert.IsType<MainViewModel>(window.DataContext);
        var originalVolume = model.Volume;
        var settingsButton = window.FindControl<Button>("SettingsButton")!;
        var settingsFlyout = Assert.IsType<Flyout>(settingsButton.Flyout);
        try
        {
            window.Styles.Add(new FluentTheme());
            model.IsMedia = true;
            model.Volume = 198;
            window.Show();
            Dispatcher.UIThread.RunJobs();

            var playbackSlider = window.FindControl<Slider>("VolumeSlider")!;
            var playbackLevel = window.FindControl<TextBlock>("PlaybackVolumeValue")!;
            var feedbackLevel = window.FindControl<TextBlock>("PlaybackFeedbackVolume")!;
            var muteButton = window.FindControl<Button>("MuteButton")!;
            Assert.Equal(0, playbackSlider.Minimum);
            Assert.Equal(200, playbackSlider.Maximum);
            Scroll(playbackSlider, new Vector(0, 1));
            Scroll(playbackLevel, new Vector(1, 0));
            Assert.Equal("199%", playbackLevel.Text);
            Scroll(window.FindControl<Grid>("MediaStage")!, new Vector(0, -1));
            Assert.Equal("198%", playbackLevel.Text);
            Assert.Equal("198%", feedbackLevel.Text);
            Click(muteButton);
            Assert.Equal(0, playbackSlider.Value);
            Assert.Equal("0%", playbackLevel.Text);
            Assert.Equal("Unmute", Avalonia.Automation.AutomationProperties.GetName(muteButton));
            Click(muteButton);
            Assert.Equal(198, playbackSlider.Value);
            Assert.Equal("Mute", Avalonia.Automation.AutomationProperties.GetName(muteButton));
            Scroll(window.FindControl<Grid>("MediaStage")!, new Vector(0, 1));

            // Headless windows have no native popup host for the extended title bar.
            var settingsContent = Assert.IsType<StackPanel>(settingsFlyout.Content);
            Grid.SetRow(settingsContent, 2);
            window.FindControl<Grid>("WindowLayout")!.Children.Add(settingsContent);
            Dispatcher.UIThread.RunJobs();
            var settingsSlider = window.FindControl<Slider>("SettingsVolumeSlider")!;
            var settingsLevel = window.FindControl<TextBlock>("SettingsVolumeValue")!;
            Assert.Equal(0, settingsSlider.Minimum);
            Assert.Equal(200, settingsSlider.Maximum);
            Assert.Equal("199%", settingsLevel.Text);
            Scroll(settingsLevel, new Vector(0, 0.5));
            Assert.Equal("199%", settingsLevel.Text);
            Scroll(settingsLevel, new Vector(0, 0.5));
            Scroll(settingsLevel, new Vector(0, 1));
            Assert.Equal(200, playbackSlider.Value);
            Assert.Equal("200%", settingsLevel.Text);

            model.Volume = 1;
            Scroll(settingsSlider, new Vector(0, -1));
            Scroll(settingsSlider, new Vector(0, -1));
            Assert.Equal("0%", settingsLevel.Text);
            Assert.Equal("0%", playbackLevel.Text);
        }
        finally
        {
            model.Volume = originalVolume;
            window.Close();
        }

        static void Scroll(Control control, Vector delta)
        {
            var root = TopLevel.GetTopLevel(control)!;
            var center = new Point(control.Bounds.Width / 2, control.Bounds.Height / 2);
            root.MouseWheel(control.TranslatePoint(center, root)!.Value, delta);
        }

        static void Click(Control control)
        {
            var root = TopLevel.GetTopLevel(control)!;
            var point = control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), root)!.Value;
            root.MouseMove(point);
            root.MouseDown(point, MouseButton.Left);
            root.MouseUp(point, MouseButton.Left);
        }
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
