using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using TeleMonocle.Core;
using Xunit;

namespace TeleMonocle.Desktop.Tests;

public sealed class AudioTrackControlsTests
{
    [AvaloniaFact]
    public void EachAudioTrackGetsACheckboxWithTheFirstTrackChecked()
    {
        var window = new MainWindow();
        try
        {
            window.ShowAudioTracks(["Track 1 · Game", "Track 2 · Microphone", "Track 3"]);

            var button = window.FindControl<Button>("AudioTrackButton")!;
            var boxes = window.FindControl<StackPanel>("AudioTrackList")!.Children.OfType<CheckBox>().ToArray();
            Assert.True(button.IsVisible);
            Assert.Equal("Track 1", window.FindControl<TextBlock>("AudioTrackLabel")!.Text);
            Assert.Contains("picker", button.Classes);
            Assert.DoesNotContain("quiet", button.Classes);
            Assert.Equal(["Track 1 · Game", "Track 2 · Microphone", "Track 3"], boxes.Select(box => (string)box.Content!));
            Assert.Equal("Track 2 · Microphone", AutomationProperties.GetName(boxes[1]));
            Assert.Equal([true, false, false], boxes.Select(box => box.IsChecked == true));
            Assert.Equal(AudioTrackMix.Single(0, 3), window.AudioMix);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void ASingleTrackFileHidesTheAudioButton()
    {
        var window = new MainWindow();
        try
        {
            window.ShowAudioTracks(["Track 1"]);
            Assert.False(window.FindControl<Button>("AudioTrackButton")!.IsVisible);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void TheOnlyCheckedTrackStaysChecked()
    {
        var window = new MainWindow();
        try
        {
            window.ShowAudioTracks(["Track 1", "Track 2"]);
            var first = window.FindControl<StackPanel>("AudioTrackList")!.Children.OfType<CheckBox>().First();

            first.IsChecked = false;

            Assert.True(first.IsChecked);
            Assert.Equal(AudioTrackMix.Single(0, 2), window.AudioMix);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void CheckingTracksWithoutPlaybackChangesNothing()
    {
        var window = new MainWindow();
        try
        {
            window.ShowAudioTracks(["Track 1", "Track 2"]);
            var second = window.FindControl<StackPanel>("AudioTrackList")!.Children.OfType<CheckBox>().Last();

            second.IsChecked = true;

            Assert.False(second.IsChecked);
            Assert.Equal(AudioTrackMix.Single(0, 2), window.AudioMix);
            Assert.False(window.FindControl<TextBlock>("AudioMixNote")!.IsVisible);
        }
        finally { window.Close(); }
    }
}
