using System.Diagnostics;
using Astra.Desktop.Core.I18n;
using Astra.Desktop.Core.Shell;
using AwAUI.Platform;

namespace Astra.Desktop.Platform;

/// <summary>
/// The menu commands and shortcuts of the Electron app (desktop/src/main.ts <c>buildAppMenu</c>, web/src/shell/commands.ts), sent to the
/// page host through <see cref="DesktopHost.RaiseMenuCommand"/> (the web's <c>onMenuCommand</c>). macOS gets a native menu bar whose
/// items carry the Cmd accelerators; Windows and Linux have no menu bar, the window handles Ctrl chords itself (<see cref="ShortcutMap"/>).
/// </summary>
public static class AppMenu
{
    /// <summary>Installs the menu / key handling for the main window.</summary>
    /// <param name="bar">The application's menu bar.</param>
    /// <param name="window">The main window.</param>
    /// <param name="active">The window with the focus: the Edit menu acts on it.</param>
    /// <param name="host">Takes the commands.</param>
    public static void Install(NativeMenuBar? bar, Window window, Func<Window?> active, DesktopHost host)
    {
        if (OperatingSystem.IsMacOS())
        {
            if (bar is null) return;
            var actions = new WindowMenuActions(
                () => (active() ?? window).Minimize(),
                () => window.ToggleMaximize(),
                () => window.WindowState = window.WindowState == WindowState.FullScreen ? WindowState.Normal : WindowState.FullScreen,
                (key, shift) => Press(active() ?? window, key, shift));
            void Apply() => bar.Menu = Build(MenuLabels.For(Loc.Language), Extra.For(Loc.Language), host.RaiseMenuCommand, window.Close, () => _ = host.RevealLogsAsync(), actions);
            Apply();
            // Electron rebuilds its menu with the locale; here the UI language can change at run time (Settings › General).
            Loc.LanguageChanged += () => UiThread.Post(Apply);
            return;
        }
        void Listen()
        {
            if (window.Host is { } ui) ui.Root.Input.PreviewKeyDown += e => OnKeyDown(e, host);
        }
        if (window.Host is null) window.Opened += _ => Listen();
        else Listen();
    }

    /// <summary>Ctrl chords on Windows / Linux; handled chords do not reach the focused control.</summary>
    internal static void OnKeyDown(KeyEvent e, DesktopHost host)
    {
        if (CodeFor(e.PhysicalKey) is not { } code) return;
        var m = e.Modifiers;
        var command = ShortcutMap.CommandFor(code, m.HasFlag(KeyModifiers.Control), m.HasFlag(KeyModifiers.Alt), m.HasFlag(KeyModifiers.Shift), m.HasFlag(KeyModifiers.Meta));
        if (command is null) return;
        e.PreventDefault();
        e.StopPropagation();
        host.RaiseMenuCommand(command);
    }

    /// <summary>The DOM <c>code</c> of the keys the shortcuts use (the web matches physical keys, not characters).</summary>
    internal static string? CodeFor(PhysicalKey key) => key switch
    {
        >= PhysicalKey.Digit1 and <= PhysicalKey.Digit6 => "Digit" + (char)('1' + (key - PhysicalKey.Digit1)),
        PhysicalKey.KeyF => "KeyF",
        PhysicalKey.KeyR => "KeyR",
        PhysicalKey.KeyN => "KeyN",
        PhysicalKey.KeyK => "KeyK",
        PhysicalKey.KeyS => "KeyS",
        PhysicalKey.Comma => "Comma",
        _ => null,
    };

    /// <summary>What the Edit and Window menus do (Electron's roles <c>editMenu</c> / <c>windowMenu</c> / <c>togglefullscreen</c>).</summary>
    internal sealed record WindowMenuActions(Action Minimize, Action Zoom, Action ToggleFullScreen, Action<PhysicalKey, bool> Edit);

    /// <summary>The labels Electron's roles bring with them (macOS localizes them; here zh / en by the UI language, as <see cref="MenuLabels"/>).</summary>
    internal sealed record Extra(string Edit, string Undo, string Redo, string Cut, string Copy, string Paste, string SelectAll,
        string Window, string Minimize, string Zoom, string FullScreen, string About, string CloseWindow)
    {
        public static Extra For(string language) => language.StartsWith("zh", StringComparison.OrdinalIgnoreCase)
            ? new("编辑", "撤销", "重做", "剪切", "拷贝", "粘贴", "全选", "窗口", "最小化", "缩放", "切换全屏幕", "关于 Astra", "关闭窗口")
            : new("Edit", "Undo", "Redo", "Cut", "Copy", "Paste", "Select All", "Window", "Minimize", "Zoom", "Toggle Full Screen", "About Astra", "Close Window");
    }

    // The menu's key equivalents (Cmd+C …) take the keystroke before the window sees it, so the menu hands it on to the focused control.
    private static void Press(Window window, PhysicalKey key, bool shift)
    {
        if (window.Host is not { } host) return;
        var modifiers = shift ? KeyModifiers.Meta | KeyModifiers.Shift : KeyModifiers.Meta;
        var name = key.ToString()[^1..];
        foreach (var type in new[] { RawKeyEventType.Down, RawKeyEventType.Up })
            host.Root.Input.DispatchKey(new RawKeyEvent(type, key, modifiers, false, 0, Stopwatch.GetElapsedTime(0), shift ? name : name.ToLowerInvariant()));
    }

    /// <summary>
    /// The macOS menu bar: the application menu's About and Settings…, then File, Edit, View (pages, find, refresh, sidebar, full screen), Window, Help —
    /// the order of Electron's template (desktop/src/main.ts <c>buildAppMenu</c>).
    /// </summary>
    internal static NativeMenu Build(MenuLabels t, Extra x, Action<string> send, Action closeWindow, Action openLogs, WindowMenuActions window)
    {
        static NativeMenuItem Item(string text, Action run, string? gesture = null) => new(text, run) { Gesture = gesture };
        static NativeMenuItem Group(string text, params ReadOnlySpan<NativeMenuItem> items)
        {
            var menu = new NativeMenu();
            foreach (var item in items) menu.Items.Add(item);
            return new NativeMenuItem(text) { Submenu = menu };
        }
        NativeMenuItem Command(string text, string command, string? gesture = null) => Item(text, () => send(command), gesture);
        NativeMenuItem Edit(string text, PhysicalKey key, bool shift = false) => Item(text, () => window.Edit(key, shift), (shift ? "Cmd+Shift+" : "Cmd+") + key.ToString()[^1..]);

        var bar = new NativeMenu();
        bar.Items.Add(new NativeMenuItem(x.About) { Role = NativeMenuItemRole.About });
        bar.Items.Add(new NativeMenuItem(t.Settings, () => send(MenuCommands.Nav("settings"))) { Role = NativeMenuItemRole.Preferences, Gesture = "Cmd+," });
        bar.Items.Add(Group(t.File, Command(t.NewProvider, MenuCommands.NewProvider, "Cmd+N"), NativeMenuItem.Separator(), Item(x.CloseWindow, closeWindow, "Cmd+W")));
        bar.Items.Add(Group(x.Edit, Edit(x.Undo, PhysicalKey.KeyZ), Edit(x.Redo, PhysicalKey.KeyZ, shift: true), NativeMenuItem.Separator(),
            Edit(x.Cut, PhysicalKey.KeyX), Edit(x.Copy, PhysicalKey.KeyC), Edit(x.Paste, PhysicalKey.KeyV), Edit(x.SelectAll, PhysicalKey.KeyA)));
        bar.Items.Add(Group(t.View,
        [
            .. ShortcutMap.NavOrder.Select((target, i) => Command(t.Nav[target], MenuCommands.Nav(target), $"Cmd+{i + 1}")),
            NativeMenuItem.Separator(),
            Command(t.Find, MenuCommands.Find, "Cmd+F"),
            Command(t.Refresh, MenuCommands.Refresh, "Cmd+R"),
            NativeMenuItem.Separator(),
            Command(t.ToggleSidebar, MenuCommands.ToggleSidebar, "Cmd+Alt+S"),
            Command(t.Palette, MenuCommands.Palette, "Cmd+K"),
            NativeMenuItem.Separator(),
            Item(x.FullScreen, window.ToggleFullScreen, "Cmd+Ctrl+F"),
        ]));
        bar.Items.Add(Group(x.Window, Item(x.Minimize, window.Minimize, "Cmd+M"), Item(x.Zoom, window.Zoom)));
        bar.Items.Add(Group(t.Help, Item(t.OpenLogs, openLogs)));
        return bar;
    }
}
