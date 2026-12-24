using System.Runtime.InteropServices;
using Astra.Desktop.Core.Tray;
using AwAUI.Imaging;
using AwAUI.Platform;

namespace Astra.Desktop.Platform.Tray;

/// <summary>The OS tray / menu-bar icon as the tray runtime uses it.</summary>
internal interface ITrayIcon : IDisposable
{
    /// <summary>Text next to the icon (macOS only; elsewhere it goes into the tooltip, which the controller already does).</summary>
    void SetTitle(string title);

    /// <summary>Hover text.</summary>
    void SetToolTip(string text);

    /// <summary>The icon's menu.</summary>
    void SetMenu(IReadOnlyList<TrayMenuItem> items, Action<TrayMenuAction> onSelect);

    /// <summary>Opens the icon's menu now (false = this platform cannot; the caller shows it some other way).</summary>
    bool PopUpMenu();

    /// <summary>The icon's screen rectangle, or the cursor position as an empty rectangle, or null. In screen units.</summary>
    ScreenRect? Anchor();
}

/// <summary>The macOS menu-bar item (<see cref="MacStatusItem"/>): primary click opens the panel, secondary click the menu.</summary>
[System.Runtime.Versioning.SupportedOSPlatform("macos")]
internal sealed class MacTrayIcon(Action<ScreenRect?> activate) : ITrayIcon
{
    private MacStatusItem? _item;

    public void Create()
    {
        _item = new MacStatusItem(TrayIconData.Template, TrayIconData.Template2x, secondary =>
        {
            if (secondary) _item?.PopUpMenu();
            else activate(Anchor());
        });
    }

    public void SetTitle(string title) => _item?.SetTitle(title);

    public void SetToolTip(string text) => _item?.SetToolTip(text);

    public void SetMenu(IReadOnlyList<TrayMenuItem> items, Action<TrayMenuAction> onSelect) => _item?.SetMenu(items, onSelect);

    public bool PopUpMenu()
    {
        _item?.PopUpMenu();
        return _item is not null;
    }

    public ScreenRect? Anchor() => _item?.Bounds();

    public void Dispose() => _item?.Dispose();
}

/// <summary>
/// Windows / Linux: AwAUI's <see cref="TrayIcon"/> (a notify icon with the system's own menu on Windows, a StatusNotifierItem over D-Bus on Linux). A left
/// click opens the panel, the right click the menu. Linux: most desktops only show the menu and never deliver a click, which is why the menu carries "Show
/// Tray Panel" there (desktop/src/tray.ts). Neither has a title next to the icon; the controller puts it in the tooltip.
/// </summary>
internal sealed class PlatformTrayIcon : ITrayIcon
{
    private readonly TrayIcon _icon;

    /// <param name="provider">The platform's tray.</param>
    /// <param name="activate">A left click (Windows; most Linux desktops never deliver one).</param>
    public PlatformTrayIcon(TrayIconProvider provider, Action<ScreenRect?> activate)
    {
        _icon = provider.Create();
        _icon.Icon = PngCodec.Decode(TrayIconData.Color);
        _icon.ToolTip = "Astra";
        _icon.ClickBehavior = TrayIconClickBehavior.ClickOpensActionRightClickOpensMenu;
        _icon.Clicked += () => activate(Anchor());
        _icon.IsVisible = true;
    }

    public void SetTitle(string title)
    {
    }

    public void SetToolTip(string text) => _icon.ToolTip = text;

    public void SetMenu(IReadOnlyList<TrayMenuItem> items, Action<TrayMenuAction> onSelect) => _icon.Menu = Build(items, onSelect);

    // The app cannot open a tray icon's menu itself; the panel's "more" button shows the same items in a popup menu instead.
    public bool PopUpMenu() => false;

    /// <summary>The cursor: the click happened there (no icon bounds on Windows; Linux has neither, so null and the popup picks a corner).</summary>
    public ScreenRect? Anchor() => OperatingSystem.IsWindows() && Win32.CursorPos() is { } p ? new ScreenRect(p.X, p.Y, 0, 0) : null;

    public void Dispose()
    {
        _icon.IsVisible = false;
        _icon.Dispose();
    }

    internal static NativeMenu Build(IReadOnlyList<TrayMenuItem> items, Action<TrayMenuAction> onSelect)
    {
        var menu = new NativeMenu();
        foreach (var item in items)
        {
            if (item.Kind == TrayMenuItemKind.Separator)
            {
                menu.Items.Add(NativeMenuItem.Separator());
                continue;
            }
            var entry = new NativeMenuItem(item.Label, item is { Submenu: null, Action: { } action } ? () => onSelect(action) : null) { IsEnabled = item.Enabled };
            if (item.Kind is TrayMenuItemKind.Checkbox or TrayMenuItemKind.Radio) entry.IsChecked = item.Checked;
            if (item.Submenu is { } sub) entry.Submenu = Build(sub, onSelect);
            menu.Items.Add(entry);
        }
        return menu;
    }
}

/// <summary>The Win32 call the tray needs: where the cursor is (the panel opens next to the click).</summary>
internal static class Win32
{
    [StructLayout(LayoutKind.Sequential)]
    private struct Point
    {
        public int X;
        public int Y;
    }

    [DllImport("user32.dll")]
    private static extern int GetCursorPos(out Point point);

    /// <summary>The cursor in physical screen pixels, or null.</summary>
    public static (int X, int Y)? CursorPos()
    {
        try
        {
            return GetCursorPos(out var p) != 0 ? (p.X, p.Y) : null;
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException)
        {
            return null;
        }
    }
}
