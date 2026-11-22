using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;
using TeleMonocle.Core;

namespace TeleMonocle.Desktop;

public sealed class WindowPlacementPersistence
{
    private readonly Window _window;
    private readonly WindowPlacementStore _store;
    private WindowPlacement? _normalPlacement;
    private readonly WindowPlacement? _savedPlacement;
    private bool _maximized;
    private bool _opened;
    private bool _captureQueued;

    private WindowPlacementPersistence(Window window, WindowPlacementStore store)
    {
        _window = window;
        _store = store;
        _savedPlacement = store.Load();
        if (_savedPlacement is not null)
        {
            _maximized = _savedPlacement.IsMaximized;
            Restore(_savedPlacement, includeFrame: false);
        }
        window.Opened += Opened;
        window.Closing += Closing;
        window.Closed += Closed;
        window.PropertyChanged += PropertyChanged;
        window.PositionChanged += PositionChanged;
    }

    public static void Attach(Window window, WindowPlacementStore store) => _ = new WindowPlacementPersistence(window, store);

    private void Restore(WindowPlacement saved, bool includeFrame)
    {
        var screens = _window.Screens;
        var point = new PixelPoint(saved.X, saved.Y);
        var screen = screens.All.FirstOrDefault(display => display.WorkingArea.Contains(point))
            ?? screens.Primary ?? screens.All.FirstOrDefault();
        if (screen is null) return;
        var area = screen.WorkingArea;
        var display = new DisplayWorkArea(area.X, area.Y, area.Width, area.Height, screen.Scaling);
        var frame = includeFrame ? _window.FrameSize : null;
        var frameWidth = frame.HasValue ? Math.Max(0, frame.Value.Width - _window.ClientSize.Width) : 0;
        var frameHeight = frame.HasValue ? Math.Max(0, frame.Value.Height - _window.ClientSize.Height) : 0;
        var placement = saved.FitToDisplay(display, _window.MinWidth, _window.MinHeight, frameWidth, frameHeight);
        _window.MinWidth = Math.Min(_window.MinWidth, placement.Width);
        _window.MinHeight = Math.Min(_window.MinHeight, placement.Height);
        _window.Width = placement.Width;
        _window.Height = placement.Height;
        _window.WindowStartupLocation = WindowStartupLocation.Manual;
        _window.Position = new PixelPoint(placement.X, placement.Y);
        _normalPlacement = placement;
    }

    private void Opened(object? sender, EventArgs e)
    {
        _opened = true;
        if (_savedPlacement is not null) Restore(_savedPlacement, includeFrame: true);
        Capture();
        if (_maximized) _window.WindowState = WindowState.Maximized;
    }

    private void PropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == Window.WindowStateProperty)
        {
            if (_window.WindowState is WindowState.Normal or WindowState.Maximized)
                _maximized = _window.WindowState == WindowState.Maximized;
            QueueCapture();
        }
        else if (e.Property == TopLevel.ClientSizeProperty) QueueCapture();
    }

    private void PositionChanged(object? sender, PixelPointEventArgs e) => QueueCapture();

    private void QueueCapture()
    {
        if (!_opened || _captureQueued) return;
        _captureQueued = true;
        Dispatcher.UIThread.Post(() => { _captureQueued = false; if (_opened) Capture(); }, DispatcherPriority.Background);
    }

    private void Capture()
    {
        if (!_opened || _window.WindowState != WindowState.Normal) return;
        var size = _window.ClientSize;
        var position = _window.Position;
        var placement = new WindowPlacement(size.Width, size.Height, position.X, position.Y);
        if (placement.IsValid()) _normalPlacement = placement;
    }

    private void Closing(object? sender, WindowClosingEventArgs e) => Capture();

    private void Closed(object? sender, EventArgs e)
    {
        _opened = false;
        if (_normalPlacement is not null) _store.Save(_normalPlacement with { IsMaximized = _maximized });
        _window.Opened -= Opened;
        _window.Closing -= Closing;
        _window.Closed -= Closed;
        _window.PropertyChanged -= PropertyChanged;
        _window.PositionChanged -= PositionChanged;
    }
}
