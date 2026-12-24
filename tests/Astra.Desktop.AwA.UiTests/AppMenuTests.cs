using Astra.Desktop.Core.Shell;
using Astra.Desktop.Platform;
using AwAUI.Platform;

namespace Astra.Desktop.UiTests;

/// <summary>The macOS menu bar and the shortcut keys.</summary>
public class AppMenuTests
{
    private static readonly AppMenu.WindowMenuActions NoActions = new(() => { }, () => { }, () => { }, (_, _) => { });

    private static List<NativeMenuItem> Items(NativeMenu bar, string title) => [.. bar.Items.Single(i => i.Text == title).Submenu!.Items.Where(i => !i.IsSeparator)];

    [Theory]
    [InlineData(PhysicalKey.Digit1, "Digit1")]
    [InlineData(PhysicalKey.Digit6, "Digit6")]
    [InlineData(PhysicalKey.KeyF, "KeyF")]
    [InlineData(PhysicalKey.Comma, "Comma")]
    [InlineData(PhysicalKey.KeyS, "KeyS")]
    public void Keys_map_to_the_dom_codes_the_shortcut_table_uses(PhysicalKey key, string code) => Assert.Equal(code, AppMenu.CodeFor(key));

    [Fact]
    public void Other_keys_are_not_shortcuts()
    {
        Assert.Null(AppMenu.CodeFor(PhysicalKey.Digit7));
        Assert.Null(AppMenu.CodeFor(PhysicalKey.KeyA));
    }

    [Fact]
    public void The_menu_has_the_electron_accelerators_and_sends_the_same_commands()
    {
        var sent = new List<string>();
        var bar = AppMenu.Build(MenuLabels.For("en"), AppMenu.Extra.For("en"), sent.Add, () => sent.Add("close"), () => sent.Add("logs"), NoActions);
        Assert.Equal(["File", "Edit", "View", "Window", "Help"], bar.Items.Where(i => i.Submenu is not null).Select(i => i.Text));

        var view = Items(bar, "View");
        Assert.Equal(["Overview", "Requests", "Clients", "Providers", "Models", "Settings", "Find", "Reload Data", "Toggle Sidebar", "Command Palette…", "Toggle Full Screen"], view.Select(i => i.Text));
        Assert.Equal(["Cmd+1", "Cmd+2", "Cmd+3", "Cmd+4", "Cmd+5", "Cmd+6", "Cmd+F", "Cmd+R", "Cmd+Alt+S", "Cmd+K", "Cmd+Ctrl+F"], view.Select(i => i.Gesture));
        foreach (var item in view.SkipLast(1)) item.RaiseClick();
        Assert.Equal(["nav:overview", "nav:requests", "nav:clients", "nav:providers", "nav:models", "nav:settings", "find", "refresh", "toggle-sidebar", "palette"], sent);

        sent.Clear();
        var file = Items(bar, "File");
        Assert.Equal(["Cmd+N", "Cmd+W"], file.Select(i => i.Gesture));
        foreach (var item in file) item.RaiseClick();
        Items(bar, "Help")[0].RaiseClick();
        bar.Items.Single(i => i.Role == NativeMenuItemRole.Preferences).RaiseClick();
        Assert.Equal(["new-provider", "close", "logs", "nav:settings"], sent);
    }

    [Fact]
    public void The_menu_carries_electrons_edit_window_and_full_screen_roles()
    {
        var did = new List<string>();
        var actions = new AppMenu.WindowMenuActions(() => did.Add("min"), () => did.Add("zoom"), () => did.Add("fs"), (key, shift) => did.Add((shift ? "shift+" : "") + key));
        var bar = AppMenu.Build(MenuLabels.For("en"), AppMenu.Extra.For("en"), _ => { }, () => { }, () => { }, actions);
        var edit = Items(bar, "Edit");
        Assert.Equal(["Undo", "Redo", "Cut", "Copy", "Paste", "Select All"], edit.Select(i => i.Text));
        Assert.Equal(["Cmd+Z", "Cmd+Shift+Z", "Cmd+X", "Cmd+C", "Cmd+V", "Cmd+A"], edit.Select(i => i.Gesture));
        foreach (var item in edit) item.RaiseClick();
        Items(bar, "View")[^1].RaiseClick();
        var window = Items(bar, "Window");
        Assert.Equal("Cmd+M", window[0].Gesture);
        foreach (var item in window) item.RaiseClick();
        Assert.Equal(["KeyZ", "shift+KeyZ", "KeyX", "KeyC", "KeyV", "KeyA", "fs", "min", "zoom"], did);
    }

    [Fact]
    public void The_menu_speaks_the_apps_language()
    {
        var bar = AppMenu.Build(MenuLabels.For("zh"), AppMenu.Extra.For("zh"), _ => { }, () => { }, () => { }, NoActions);
        Assert.Equal(["文件", "编辑", "显示", "窗口", "帮助"], bar.Items.Where(i => i.Submenu is not null).Select(i => i.Text));
        Assert.Equal("概览", Items(bar, "显示")[0].Text);
        Assert.Equal("切换全屏幕", Items(bar, "显示")[^1].Text);
    }
}
