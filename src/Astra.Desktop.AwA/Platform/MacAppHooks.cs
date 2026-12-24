using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Astra.Desktop.Platform.Tray;

namespace Astra.Desktop.Platform;

/// <summary>
/// What AwAUI's macOS application object leaves to the app: re-opening it from Finder / Launchpad / Spotlight, a quit that comes from the system (⌘Q,
/// logging out; AppKit ends the process itself, so nothing after the run loop runs), and a start without a Dock icon or stealing the focus.
/// </summary>
[SupportedOSPlatform("macos")]
internal static class MacAppHooks
{
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate long TerminateImp(IntPtr self, IntPtr cmd, IntPtr sender);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate byte ReopenImp(IntPtr self, IntPtr cmd, IntPtr app, byte visible);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate byte IgnoreImp(IntPtr self, IntPtr cmd, IntPtr argument);

    // Kept alive for the process: the runtime holds only the function pointers.
    private static readonly TerminateImp Terminate = OnTerminate;
    private static readonly ReopenImp Reopen = OnReopen;
    private static readonly IgnoreImp Ignore = (_, _, _) => 1;
    private static readonly Dictionary<string, IntPtr> Muted = [];
    private static Action? _quitting;
    private static Action? _reopened;

    [DllImport("/usr/lib/libobjc.A.dylib")]
    private static extern IntPtr class_getInstanceMethod(IntPtr cls, IntPtr sel);

    [DllImport("/usr/lib/libobjc.A.dylib")]
    private static extern IntPtr method_setImplementation(IntPtr method, IntPtr imp);

    /// <summary>
    /// Before the window system starts, for a start into the menu bar: AwAUI makes the app a regular one (Dock icon) and activates it, which would flash an
    /// icon and take the focus from whatever the user is doing. Both are switched off until <see cref="AllowDock"/> / <see cref="AllowActivation"/>.
    /// </summary>
    public static void StartQuietly()
    {
        try
        {
            NativeLibrary.Load("/System/Library/Frameworks/AppKit.framework/AppKit");
            Mute("setActivationPolicy:");
            Mute("activateIgnoringOtherApps:");
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException)
        {
            // An icon that flashes is the worst of it.
        }
    }

    /// <summary>The app may choose its activation policy (Dock icon) again.</summary>
    public static void AllowDock() => Restore("setActivationPolicy:");

    /// <summary>The app may activate itself again.</summary>
    public static void AllowActivation() => Restore("activateIgnoringOtherApps:");

    /// <summary>Answers the system once the app object exists.</summary>
    /// <param name="quitting">The process is about to end: clean up now, synchronously.</param>
    /// <param name="reopened">The app was opened again while it runs.</param>
    public static void Install(Action quitting, Action reopened)
    {
        _quitting = quitting;
        _reopened = reopened;
        var instance = ObjC.Send(ObjC.App, ObjC.Sel("delegate"));
        if (instance == IntPtr.Zero) return;
        var cls = ObjC.Send(instance, ObjC.Sel("class"));
        ObjC.class_addMethod(cls, ObjC.Sel("applicationShouldTerminate:"), Marshal.GetFunctionPointerForDelegate(Terminate), "q@:@");
        ObjC.class_addMethod(cls, ObjC.Sel("applicationShouldHandleReopen:hasVisibleWindows:"), Marshal.GetFunctionPointerForDelegate(Reopen), "c@:@c");
        // AppKit asks a delegate what it answers to when it is set.
        ObjC.Send(ObjC.App, ObjC.Sel("setDelegate:"), IntPtr.Zero);
        ObjC.Send(ObjC.App, ObjC.Sel("setDelegate:"), instance);
    }

    private static void Mute(string selector)
    {
        var method = class_getInstanceMethod(ObjC.Class("NSApplication"), ObjC.Sel(selector));
        if (method != IntPtr.Zero) Muted[selector] = method_setImplementation(method, Marshal.GetFunctionPointerForDelegate(Ignore));
    }

    private static void Restore(string selector)
    {
        if (!Muted.Remove(selector, out var original)) return;
        method_setImplementation(class_getInstanceMethod(ObjC.Class("NSApplication"), ObjC.Sel(selector)), original);
    }

    private static long OnTerminate(IntPtr self, IntPtr cmd, IntPtr sender)
    {
        try
        {
            _quitting?.Invoke();
        }
        catch (Exception e)
        {
            Console.Error.WriteLine($"[astra] quit: {e.Message}");
        }
        // NSTerminateNow: never hold up a logout.
        return 1;
    }

    private static byte OnReopen(IntPtr self, IntPtr cmd, IntPtr app, byte visible)
    {
        try
        {
            _reopened?.Invoke();
        }
        catch (Exception e)
        {
            Console.Error.WriteLine($"[astra] reopen: {e.Message}");
        }
        return 0;
    }
}
