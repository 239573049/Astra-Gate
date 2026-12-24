using System.Diagnostics;
using System.Runtime.Versioning;
using AwAUI;

namespace Astra.Desktop.Platform.Tray;

/// <summary>
/// A quiet, one-off desktop notification (Electron's <c>new Notification({ title, body, silent: true }).show()</c> in desktop/src/tray.ts
/// <c>notify</c>), used for the one-time "still running in the tray" notice when the main window is first closed.
/// <para>
/// AwAUI's notifications need an identity the app has no way to register on every platform, so each platform gets the cheapest AOT-safe native route, and an in-app equivalent covers the rest:
/// <list type="bullet">
/// <item>macOS, packaged (a bundle identifier exists): <c>NSUserNotificationCenter</c> through the same blittable libobjc calls the menu-bar
/// item uses — the route Electron itself takes for an unauthorized, silent notification. Without a bundle (a dev run) the center is nil.</item>
/// <item>Linux: <c>notify-send</c> (libnotify, i.e. the freedesktop Notifications D-Bus service Electron talks to) when it is on PATH.</item>
/// <item>Windows and every fallback: <see cref="NoticeWindow"/>, a small frameless always-on-top card in the corner where the OS shows its own
/// notifications (bottom right; top right on macOS), closing itself after a few seconds. Windows toasts need an AppUserModelID registered by a
/// Start-menu shortcut plus WinRT activation, and the tray balloon needs the tray icon's own HWND, which <c>TrayIcon</c> does not expose.</item>
/// </list>
/// </para>
/// </summary>
internal static class DesktopNotifier
{
    /// <summary>
    /// Shows the notification; never throws (a notice that cannot be shown is just skipped). <paramref name="onClick"/> runs when the
    /// in-app notice is clicked (Electron's notification 'click'); the OS routes do not report clicks back.
    /// </summary>
    public static void Show(string title, string body, Action? onClick = null)
    {
        try
        {
            if (OperatingSystem.IsMacOS() && MacNotify(title, body)) return;
            if (OperatingSystem.IsLinux() && NotifySend(title, body)) return;
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException or System.ComponentModel.Win32Exception or InvalidOperationException or IOException)
        {
            // Fall through to the in-app notice.
        }
        UiThread.Post(() => NoticeWindow.Show(title, body, onClick));
    }

    [SupportedOSPlatform("macos")]
    private static bool MacNotify(string title, string body)
    {
        var bundle = ObjC.Send(ObjC.Class("NSBundle"), ObjC.Sel("mainBundle"));
        if (bundle == IntPtr.Zero || ObjC.Send(bundle, ObjC.Sel("bundleIdentifier")) == IntPtr.Zero) return false;
        var centerClass = ObjC.Class("NSUserNotificationCenter");
        if (centerClass == IntPtr.Zero) return false;
        var center = ObjC.Send(centerClass, ObjC.Sel("defaultUserNotificationCenter"));
        if (center == IntPtr.Zero) return false;
        var note = ObjC.New("NSUserNotification");
        try
        {
            ObjC.Send(note, ObjC.Sel("setTitle:"), ObjC.Str(title));
            ObjC.Send(note, ObjC.Sel("setInformativeText:"), ObjC.Str(body));
            // silent: true — no soundName.
            ObjC.Send(center, ObjC.Sel("deliverNotification:"), note);
        }
        finally
        {
            ObjC.Release(note);
        }
        return true;
    }

    private static bool NotifySend(string title, string body)
    {
        var exe = FindOnPath("notify-send");
        if (exe is null) return false;
        var psi = new ProcessStartInfo(exe) { UseShellExecute = false, CreateNoWindow = true };
        foreach (var a in new[] { "--app-name=Astra", "--urgency=low", title, body }) psi.ArgumentList.Add(a);
        using var p = Process.Start(psi);
        return p is not null;
    }

    private static string? FindOnPath(string name)
    {
        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            var candidate = Path.Combine(dir, name);
            if (File.Exists(candidate)) return candidate;
        }
        return null;
    }
}

/// <summary>
/// The in-app notification card (see <see cref="DesktopNotifier"/>): 340 px wide, the tray panel's surface and border tokens, an icon, the
/// title and the message; a click or <see cref="Lifetime"/> closes it. It never takes focus — like an OS notification it must not steal the keyboard from
/// whatever the user switched to after closing the window.
/// </summary>
internal static class NoticeWindow
{
    /// <summary>How long the card stays up.</summary>
    public static readonly TimeSpan Lifetime = TimeSpan.FromSeconds(8);

    private const double CardWidth = 340;
    private const double Margin = 16;

    /// <summary>Shows a card in the notification corner of the primary screen.</summary>
    public static Window Show(string title, string body, Action? onClick = null)
    {
        Window? window = null;
        window = CardWindow.Show(
            new NoticeCard
            {
                Title = title,
                Body = body,
                Clickable = onClick is not null,
                Pressed = () =>
                {
                    window?.Close();
                    onClick?.Invoke();
                },
            },
            CardWidth, activate: false,
            // macOS shows notifications top right, under the menu bar; Windows / Linux trays sit at the bottom.
            (area, size) => OperatingSystem.IsMacOS()
                ? new Point((float)(area.Right - size.Width - Margin), (float)(area.Y + Margin))
                : CardWindow.BottomRight(area, size, Margin));
        UiThread.After(Lifetime, () => window.Close());
        return window;
    }
}

/// <summary>The notification card.</summary>
public sealed partial class NoticeCard : View
{
    /// <summary>The title.</summary>
    public string Title { get; set; } = "";

    /// <summary>The message.</summary>
    public string Body { get; set; } = "";

    /// <summary>Whether a click does more than close it.</summary>
    public bool Clickable { get; set; }

    /// <summary>The card was pressed.</summary>
    public Action? Pressed { get; set; }

    /// <inheritdoc />
    protected override Node Render() => new Div
    {
        Class = Ui.Join("p-1.5 text-[13px] text-foreground", Clickable ? "cursor-pointer" : null),
        OnPointerDown = e =>
        {
            e.PreventDefault();
            Pressed?.Invoke();
        },
        Children =
        [
            new Div
            {
                Role = Role.Alert,
                Class = "flex flex-row items-start gap-2.5 rounded-[12px] border border-border bg-surface-raised px-3.5 py-3 shadow-[0_2px_6px_rgb(0_0_0/0.2)]",
                Children =
                [
                    Ui.Icon(LucideIconKind.Info, 18, Ink.Accent, "shrink-0"),
                    Ui.Stack(4, Ui.Text(Title, 13, weight: Weight.SemiBold), Ui.Text(Body, 12.5, Ink.Secondary, wrap: true)),
                ],
            },
        ],
    };
}
