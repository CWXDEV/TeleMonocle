using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Transformation;
using Avalonia.Threading;

namespace TeleMonocle.Desktop;

// In full screen the title bar leaves the layout so media fills the screen. It moves into a popup, which can sit
// above the native video surface, and slides down while the pointer is at the top edge.
public sealed partial class MainWindow
{
    private static readonly TimeSpan TitleBarSlideDuration = TimeSpan.FromMilliseconds(180);
    private static readonly TimeSpan TitleBarHideDelay = TimeSpan.FromMilliseconds(450);
    private const double TitleBarHotZone = 4;
    private readonly DispatcherTimer _fullscreenPointerTimer = new() { Interval = TimeSpan.FromMilliseconds(50) };
    private readonly DispatcherTimer _hideTitleBar = new();
    private readonly DispatcherTimer _closeTitleBarPopup = new();
    private bool _titleBarInPopup;
    private bool _titleBarRevealed;
    private Point? _lastWindowPointer;

    private void WireFullscreenChrome()
    {
        _hideTitleBar.Interval = TitleBarHideDelay;
        _closeTitleBarPopup.Interval = TitleBarSlideDuration + TimeSpan.FromMilliseconds(40);
        _fullscreenPointerTimer.Tick += (_, _) => UpdateFullscreenTitleBar();
        _hideTitleBar.Tick += (_, _) =>
        {
            _hideTitleBar.Stop();
            if (!TitleBarNeeded()) SetTitleBarRevealed(false);
        };
        _closeTitleBarPopup.Tick += (_, _) =>
        {
            _closeTitleBarPopup.Stop();
            if (!_titleBarRevealed) TitleBarPopup.IsOpen = false;
        };
        AddHandler(PointerMovedEvent, (_, e) => _lastWindowPointer = e.GetPosition(this),
            Avalonia.Interactivity.RoutingStrategies.Tunnel, handledEventsToo: true);
        SizeChanged += (_, _) => { if (_titleBarInPopup) FitTitleBarToWindow(); };
    }

    private void ApplyFullscreenChrome(bool fullscreen)
    {
        if (fullscreen == _titleBarInPopup) return;
        if (OperatingSystem.IsWindows())
        {
            // Without drawn decorations Avalonia shows no title bar popover of its own at the top edge.
            ExtendClientAreaToDecorationsHint = !fullscreen;
            WindowDecorations = fullscreen ? WindowDecorations.None : WindowDecorations.BorderOnly;
        }

        _titleBarInPopup = fullscreen;
        RefreshUpdateBanner();
        _hideTitleBar.Stop();
        _closeTitleBarPopup.Stop();
        if (fullscreen)
        {
            WindowLayout.Children.Remove(TitleBar);
            FitTitleBarToWindow();
            TitleBar.RenderTransform = HiddenTitleBarTransform();
            TitleBar.Transitions =
            [
                new TransformOperationsTransition
                {
                    Property = RenderTransformProperty, Duration = TitleBarSlideDuration, Easing = new CubicEaseOut()
                }
            ];
            TitleBarPopup.Child = TitleBar;
            _titleBarRevealed = false;
            _fullscreenPointerTimer.Start();
        }
        else
        {
            _fullscreenPointerTimer.Stop();
            _titleBarRevealed = false;
            TitleBarPopup.IsOpen = false;
            TitleBarPopup.Child = null;
            TitleBar.Transitions = null;
            TitleBar.RenderTransform = null;
            TitleBar.ClearValue(WidthProperty);
            WindowLayout.Children.Insert(0, TitleBar);
        }
    }

    // A popup sizes to its content but caps that at the monitor's working area, which leaves a strip uncovered
    // in full screen. Give the bar and its popup root the full-screen client width (in DIPs) explicitly.
    private void FitTitleBarToWindow()
    {
        TitleBar.Width = ClientSize.Width;
        if (TopLevel.GetTopLevel(TitleBar) is PopupRoot root) root.Width = ClientSize.Width;
    }

    private ITransform HiddenTitleBarTransform() =>
        TransformOperations.Parse($"translateY({-Math.Max(TitleBar.Bounds.Height, 48)}px)");

    private void UpdateFullscreenTitleBar()
    {
        if (!_titleBarInPopup || WindowState == WindowState.Minimized || !IsActive && !_titleBarRevealed) return;
        var pointer = PointerInWindow();
        var atTopEdge = pointer is { } p && p.Y <= TitleBarHotZone && p.X >= 0 && p.X <= ClientSize.Width;
        if (atTopEdge) SetTitleBarRevealed(true);
        if (!_titleBarRevealed) return;
        if (TitleBarNeeded() || pointer is { } q && q.Y <= TitleBar.Bounds.Height + 8) _hideTitleBar.Stop();
        else if (!_hideTitleBar.IsEnabled) _hideTitleBar.Start();
    }

    private bool TitleBarNeeded() =>
        TitleBar.IsPointerOver || TitleBar.IsKeyboardFocusWithin ||
        SettingsButton.Flyout?.IsOpen == true || QueueButton.Flyout?.IsOpen == true;

    private void SetTitleBarRevealed(bool revealed)
    {
        if (revealed == _titleBarRevealed) return;
        _titleBarRevealed = revealed;
        if (revealed)
        {
            _closeTitleBarPopup.Stop();
            TitleBarPopup.IsOpen = true;
            FitTitleBarToWindow();
            // Let the popup lay out first, so the slide starts from the bar's real height.
            Dispatcher.UIThread.Post(() =>
            {
                if (_titleBarRevealed) TitleBar.RenderTransform = TransformOperations.Parse("translateY(0px)");
            }, DispatcherPriority.Render);
        }
        else
        {
            TitleBar.RenderTransform = HiddenTitleBarTransform();
            _closeTitleBarPopup.Start();
        }
    }

    private Point? PointerInWindow()
    {
        if (OperatingSystem.IsWindows() && GetCursorPos(out var cursor))
            return this.PointToClient(new PixelPoint(cursor.X, cursor.Y));
        return _lastWindowPointer;
    }
}
