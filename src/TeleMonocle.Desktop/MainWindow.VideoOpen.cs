using System.Runtime.Versioning;
using Avalonia.Controls;
using Avalonia.Threading;
using TeleMonocle.Core;
using TeleMonocle.Desktop.Platforms;

namespace TeleMonocle.Desktop;

public sealed partial class MainWindow
{
    private CancellationTokenSource? _videoOpenRequests;

    private void WireVideoOpenRequests()
    {
        if (!OperatingSystem.IsWindows()) return;
        Opened += (_, _) => RefreshVideoOpenRequests();
        _viewModel.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(MainViewModel.ReuseVideoWindow) && IsVisible) RefreshVideoOpenRequests();
        };
    }

    private void RefreshVideoOpenRequests()
    {
        if (!OperatingSystem.IsWindows()) return;
        if (!_viewModel.ReuseVideoWindow || _closing) StopVideoOpenRequests();
        else if (_videoOpenRequests is null)
        {
            var lifetime = new CancellationTokenSource();
            _videoOpenRequests = lifetime;
            _ = ListenForVideoOpensAsync(lifetime);
        }
    }

    private void StopVideoOpenRequests()
    {
        var lifetime = _videoOpenRequests;
        _videoOpenRequests = null;
        lifetime?.Cancel();
    }

    [SupportedOSPlatform("windows")]
    private async Task ListenForVideoOpensAsync(CancellationTokenSource lifetime)
    {
        try
        {
            await VideoOpenRequests.ListenAsync(VideoOpenRequests.PipeName(), async (path, token) =>
                await Dispatcher.UIThread.InvokeAsync(() => AcceptVideoOpen(path), DispatcherPriority.Normal, token), lifetime.Token);
        }
        finally
        {
            if (ReferenceEquals(_videoOpenRequests, lifetime)) _videoOpenRequests = null;
            lifetime.Dispose();
        }
    }

    private bool AcceptVideoOpen(string path)
    {
        if (_closing || !_viewModel.ReuseVideoWindow || !Path.IsPathFullyQualified(path) ||
            MediaFile.Classify(path) != MediaKind.Video || !File.Exists(path)) return false;
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
        Dispatcher.UIThread.Post(() => _ = OpenForwardedVideoAsync(path));
        return true;
    }

    private async Task OpenForwardedVideoAsync(string path)
    {
        if (_viewModel.IsExporting)
        {
            _viewModel.Status = "The new video will open after the current export finishes.";
            await _exportTask;
        }
        if (!_closing) await OpenSelectionAsync([path], reuseWindow: true);
    }
}
