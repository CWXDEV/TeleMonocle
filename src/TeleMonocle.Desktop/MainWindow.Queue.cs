using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using TeleMonocle.Core;

namespace TeleMonocle.Desktop;

public sealed partial class MainWindow
{
    private const int QueueAppendLimit = 200;
    private int _queueIndex = -1;

    private async Task<string[]> PickMediaFilesAsync(string title)
    {
        StartupDiagnostics.Write("File picker requested");
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = title,
            AllowMultiple = true,
            FileTypeFilter = [new FilePickerFileType("Media files")
            {
                Patterns = MediaFile.ImageExtensions.Concat(MediaFile.VideoExtensions).Concat(MediaFile.AudioExtensions)
                    .Select(extension => "*" + extension).ToArray()
            }, FilePickerFileTypes.All]
        });
        StartupDiagnostics.Write("File picker returned");
        return files.Select(file => file.TryGetLocalPath()).OfType<string>().ToArray();
    }

    private async void AddFilesClick(object? sender, RoutedEventArgs e)
    {
        if (_closing || _viewModel.IsBusy || _viewModel.IsExporting) return;
        try
        {
            var paths = await PickMediaFilesAsync("Add files to queue");
            if (paths.Length > 0) await AppendQueueAsync(paths);
        }
        catch (Exception exception) { _viewModel.Status = UserMessage(exception); }
    }

    private static IEnumerable<MediaQueueEntry> GetQueueEntries(IEnumerable<string> paths)
    {
        foreach (var path in paths)
            if (MediaFile.Classify(path) is { } kind && File.Exists(path))
                yield return new MediaQueueEntry(path, kind);
    }

    private async Task OpenSelectionAsync(IEnumerable<string> paths, bool reuseWindow = false)
    {
        var entries = GetQueueEntries(paths).ToArray();
        if (entries.Length == 0)
        {
            _viewModel.Status = "The selection contains no supported local media files.";
            return;
        }
        var (queue, index) = QueueForOpenSelection(entries, reuseWindow || _viewModel.ReuseVideoWindow);
        await RequestOpenAsync(queue[index].Path, index, queue);
    }

    internal (MediaQueueEntry[] Queue, int Index) QueueForOpenSelection(MediaQueueEntry[] entries, bool reuseWindow)
    {
        if (!reuseWindow || entries is not [{ Kind: MediaKind.Video } video] ||
            _queueIndex < 0 || _queueIndex >= _viewModel.Queue.Count) return (entries, 0);
        var queue = _viewModel.Queue.ToArray();
        queue[_queueIndex] = video;
        return (queue, _queueIndex);
    }

    private async Task AppendQueueAsync(IEnumerable<string> paths)
    {
        if (_closing || _viewModel.IsBusy || _viewModel.IsExporting) return;
        var entries = GetQueueEntries(paths).ToArray();
        if (entries.Length == 0)
        {
            _viewModel.Status = "Choose supported local media files to add to the queue.";
            return;
        }

        var firstAdded = _viewModel.Queue.Count;
        var added = Math.Min(entries.Length, Math.Max(0, QueueAppendLimit - firstAdded));
        for (var i = 0; i < added; i++)
            _viewModel.Queue.Add(entries[i]);
        UpdateQueueControls();
        if (added > 0 && MediaQueueList.SelectedIndex < 0)
            MediaQueueList.SelectedIndex = firstAdded;

        var startPlayback = added > 0 && _viewModel.IsEmpty;
        if (startPlayback)
        {
            await OpenQueueItemAsync(firstAdded);
            if (_closing || _viewModel.IsEmpty) return;
        }
        if (added < entries.Length)
            _viewModel.Status = $"Added {added} of {entries.Length} files. You can add files to a queue of up to {QueueAppendLimit} items.";
        else if (!startPlayback)
            _viewModel.Status = added == 1 ? "Added 1 file to the queue." : $"Added {added} files to the queue.";
    }

    private void ReplaceQueue(IEnumerable<MediaQueueEntry> entries, int index)
    {
        _viewModel.Queue.Clear();
        foreach (var entry in entries) _viewModel.Queue.Add(entry);
        SetQueueIndex(index);
    }

    private void SetQueueIndex(int index)
    {
        _queueIndex = index;
        MediaQueueList.SelectedIndex = index;
        UpdateQueueControls();
    }

    private void UpdateQueueControls()
    {
        var count = _viewModel.Queue.Count;
        _viewModel.HasFileSelection = count > 1;
        _viewModel.CanGoToPreviousFile = _queueIndex > 0;
        _viewModel.CanGoToNextFile = _queueIndex + 1 < count;
        _viewModel.FileSelectionPosition = count > 1 && _queueIndex >= 0 ? $"{_queueIndex + 1} of {count}" : "";
    }

    private void ClearQueueClick(object? sender, RoutedEventArgs e)
    {
        if (_closing || _viewModel.IsBusy || _viewModel.IsExporting) return;
        if (_path is { } path && _kind is { } kind)
            ReplaceQueue([new MediaQueueEntry(path, kind)], 0);
        else
            ReplaceQueue([], -1);
    }

    private async void OpenSelectedClick(object? sender, RoutedEventArgs e)
    {
        var index = MediaQueueList.SelectedIndex;
        if (!_viewModel.IsBusy && index >= 0 && index < _viewModel.Queue.Count)
            await OpenQueueItemAsync(index);
    }

    private Task OpenQueueItemAsync(int index) => RequestOpenAsync(_viewModel.Queue[index].Path, index);

    private Task PlayNextQueuedSongAsync()
    {
        var index = _queueIndex + 1;
        while (index < _viewModel.Queue.Count && _viewModel.Queue[index].Kind == MediaKind.Audio)
        {
            if (File.Exists(_viewModel.Queue[index].Path)) return OpenQueueItemAsync(index);
            index++;
        }
        if (index > _queueIndex + 1) _viewModel.Status = "The next queued tracks could not be found.";
        return Task.CompletedTask;
    }
}
