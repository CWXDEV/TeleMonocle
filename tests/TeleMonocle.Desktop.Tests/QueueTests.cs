using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using TeleMonocle.Core;
using SkiaSharp;
using Xunit;

namespace TeleMonocle.Desktop.Tests;

public sealed class QueueTests
{
    [AvaloniaFact]
    public async Task DroppingMultipleSongsAppendsToTheTargetWindow()
    {
        var directory = Directory.CreateTempSubdirectory("TeleMonocle.MusicDrop.");
        var target = new MainWindow();
        var other = new MainWindow();
        try
        {
            target.Show();
            other.Show();
            var model = Assert.IsType<MainViewModel>(target.DataContext);
            model.IsEmpty = false;
            model.Queue.Add(new("already-queued.mp3", MediaKind.Audio));
            using var data = new DataTransfer();
            foreach (var name in new[] { "first.flac", "second.mp3" })
            {
                var path = Path.Combine(directory.FullName, name);
                File.WriteAllBytes(path, []);
                var file = await target.StorageProvider.TryGetFileFromPathAsync(path);
                Assert.NotNull(file);
                data.Add(DataTransferItem.CreateFile(file));
            }

            var drop = new DragEventArgs(DragDrop.DropEvent, data, target, default, KeyModifiers.None);
            target.RaiseEvent(drop);

            Assert.True(drop.Handled);
            Assert.Equal(new[] { "already-queued.mp3", "first.flac", "second.mp3" }, model.Queue.Select(item => item.Name));
            Assert.Empty(Assert.IsType<MainViewModel>(other.DataContext).Queue);
        }
        finally
        {
            target.Close();
            other.Close();
            directory.Delete(recursive: true);
        }
    }

    [AvaloniaFact]
    public async Task MixedSelectionKeepsItsOrderWhenOpeningAnItemFromTheQueue()
    {
        var directory = Directory.CreateTempSubdirectory("TeleMonocle.Queue.");
        var first = Path.Combine(directory.FullName, "first.png");
        var clip = Path.Combine(directory.FullName, "clip.mp4");
        var song = Path.Combine(directory.FullName, "song.flac");
        var last = Path.Combine(directory.FullName, "last.png");
        using var bitmap = new SKBitmap(16, 16);
        using var encoded = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        File.WriteAllBytes(first, encoded.ToArray());
        File.WriteAllBytes(clip, []);
        File.WriteAllBytes(song, []);
        File.WriteAllBytes(last, encoded.ToArray());

        var window = new MainWindow(null, initialSelection: [first, clip, song, last]);
        try
        {
            window.Show();
            var model = Assert.IsType<MainViewModel>(window.DataContext);
            await WaitForImageAsync(model, "first.png");
            Assert.Equal("1 of 4", model.FileSelectionPosition);
            Assert.Equal([MediaKind.Image, MediaKind.Video, MediaKind.Audio, MediaKind.Image], model.Queue.Select(item => item.Kind));

            var openButton = window.FindControl<Button>("OpenButton")!;
            var openStayedEnabled = openButton.IsEffectivelyEnabled;
            openButton.PropertyChanged += (_, e) =>
            {
                if (e.Property == InputElement.IsEffectivelyEnabledProperty)
                    openStayedEnabled &= openButton.IsEffectivelyEnabled;
            };
            window.FindControl<ListBox>("MediaQueueList")!.SelectedIndex = 3;
            window.FindControl<Button>("OpenSelectedButton")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

            await WaitForImageAsync(model, "last.png");
            Assert.True(openStayedEnabled, "Open should stay enabled while changing queue items.");
            Assert.Equal("4 of 4", model.FileSelectionPosition);
            Assert.Equal(["first.png", "clip.mp4", "song.flac", "last.png"], model.Queue.Select(item => item.Name));
        }
        finally
        {
            window.Close();
            directory.Delete(recursive: true);
        }
    }

    [AvaloniaFact]
    public async Task ReusingTheWindowReplacesOnlyTheCurrentQueueItem()
    {
        var directory = Directory.CreateTempSubdirectory("TeleMonocle.QueueReuse.");
        var first = Path.Combine(directory.FullName, "first.png");
        var current = Path.Combine(directory.FullName, "current.png");
        var video = Path.Combine(directory.FullName, "new clip.mp4");
        var last = Path.Combine(directory.FullName, "last.png");
        using var bitmap = new SKBitmap(16, 16);
        using var encoded = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        foreach (var path in new[] { first, current, last }) File.WriteAllBytes(path, encoded.ToArray());

        var window = new MainWindow(null, initialSelection: [first, current, last]);
        try
        {
            window.Show();
            var model = Assert.IsType<MainViewModel>(window.DataContext);
            await WaitForImageAsync(model, "first.png");
            window.FindControl<ListBox>("MediaQueueList")!.SelectedIndex = 1;
            window.FindControl<Button>("OpenSelectedButton")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await WaitForImageAsync(model, "current.png");

            var selection = new MediaQueueEntry[] { new(video, MediaKind.Video) };
            var (queue, index) = window.QueueForOpenSelection(selection, reuseWindow: true);
            Assert.Equal(["first.png", "new clip.mp4", "last.png"], queue.Select(item => item.Name));
            Assert.Equal(1, index);
            Assert.Equal((selection, 0), window.QueueForOpenSelection(selection, reuseWindow: false));
        }
        finally
        {
            window.Close();
            directory.Delete(recursive: true);
        }
    }

    private static async Task WaitForImageAsync(MainViewModel model, string name)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        while (model.IsBusy || !model.IsImage || model.FileName != name)
            await Task.Delay(10, timeout.Token);
    }
}
