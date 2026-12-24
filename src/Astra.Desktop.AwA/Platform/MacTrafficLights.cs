using System.Runtime.Versioning;
using Astra.Desktop.Platform.Tray;

namespace Astra.Desktop.Platform;

/// <summary>
/// Puts the native traffic lights where Electron's <c>trafficLightPosition</c> does (<see cref="ChromeSpec.TrafficLightX"/> /
/// <see cref="ChromeSpec.TrafficLightY"/>, the cluster's top-left in DIPs from the window's top-left): the title-bar container is made tall enough for them
/// and the three <c>NSWindow standardWindowButton:</c> views are moved in it. AppKit resets both whenever it lays the title bar out (resize, full screen,
/// activation), so the placement is checked after every frame and those events, and applied again when it is off.
/// </summary>
[SupportedOSPlatform("macos")]
internal static class MacTrafficLights
{
    // NSWindowCloseButton, NSWindowMiniaturizeButton, NSWindowZoomButton.
    private static readonly long[] Kinds = [0, 1, 2];

    /// <summary>Places the lights of a shown window and keeps them there.</summary>
    public static void Install(Window window, double x, double y, double spacing)
    {
        void Apply() => Place(window, x, y, spacing);
        Apply();
        if (window.Host is { } host) host.FrameCompleted += _ => Apply();
        window.Activated += _ => Apply();
        window.Deactivated += _ => Apply();
        window.StateChanged += _ => Apply();
    }

    private static void Place(Window window, double x, double y, double spacing)
    {
        if (window.IsClosed || window.WindowState == AwAUI.Platform.WindowState.FullScreen || window.TryGetPlatformHandle() is not { } handle) return;
        var ns = handle.Handle;
        var close = ObjC.SendLong(ns, ObjC.Sel("standardWindowButton:"), Kinds[0]);
        if (close == IntPtr.Zero) return;
        var bar = ObjC.Send(close, ObjC.Sel("superview"));
        var container = bar == IntPtr.Zero ? IntPtr.Zero : ObjC.Send(bar, ObjC.Sel("superview"));
        if (container == IntPtr.Zero) return;
        var size = ObjC.GetRect(close, ObjC.Sel("frame"));
        // Cocoa's origin is bottom-left; the container hugs the window's top edge.
        var height = y + size.Height + y;
        var frame = ObjC.GetRect(ns, ObjC.Sel("frame"));
        var now = ObjC.GetRect(container, ObjC.Sel("frame"));
        if (Math.Abs(now.Height - height) > 0.5 || Math.Abs(now.Y - (frame.Height - height)) > 0.5)
        {
            ObjC.SendDouble2(container, ObjC.Sel("setFrameOrigin:"), now.X, frame.Height - height);
            ObjC.SendDouble2(container, ObjC.Sel("setFrameSize:"), now.Width, height);
        }
        var left = x;
        foreach (var kind in Kinds)
        {
            var button = ObjC.SendLong(ns, ObjC.Sel("standardWindowButton:"), kind);
            if (button == IntPtr.Zero) continue;
            var at = ObjC.GetRect(button, ObjC.Sel("frame"));
            if (Math.Abs(at.X - left) > 0.5 || Math.Abs(at.Y - y) > 0.5) ObjC.SendDouble2(button, ObjC.Sel("setFrameOrigin:"), left, y);
            left += spacing;
        }
    }
}
