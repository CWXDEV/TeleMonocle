using System.Runtime.InteropServices;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Platform;
using LibVLCSharp.Avalonia;

namespace TeleMonocle.Desktop;

internal sealed class PlaybackVideoView : VideoView
{
    public PlaybackVideoView(EventHandler<PointerWheelEventArgs> wheel, EventHandler<PointerReleasedEventArgs> click,
        EventHandler<PointerEventArgs> move)
    {
        if (OperatingSystem.IsWindows()) return;
        var overlay = new Border { Background = Brushes.Transparent };
        overlay.AttachedToVisualTree += (_, _) =>
        {
            if (TopLevel.GetTopLevel(overlay) is Window window) window.ShowActivated = false;
        };
        overlay.PointerWheelChanged += wheel;
        overlay.PointerReleased += click;
        overlay.PointerMoved += move;
        Content = overlay;
    }

    protected override IPlatformHandle CreateNativeControlCore(IPlatformHandle parent)
    {
        // Avalonia gives each native control its own holder HWND. Exclude the whole holder from mouse hit testing.
        if (OperatingSystem.IsWindows() && parent.HandleDescriptor == "HWND") EnableWindow(parent.Handle, false);
        return base.CreateNativeControlCore(parent);
    }

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern int EnableWindow(nint window, [MarshalAs(UnmanagedType.Bool)] bool enable);
}
