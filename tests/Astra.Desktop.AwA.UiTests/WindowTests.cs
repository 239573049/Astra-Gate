using Astra.Desktop.Components.Kit;
using Astra.Desktop.Components.Update;
using Astra.Desktop.Core.Shell;
using Astra.Desktop.Core.Tray;
using Astra.Desktop.Core.Update;
using Astra.Desktop.Platform;
using Astra.Desktop.Platform.Tray;
using Astra.Desktop.Theme;
using AwA.Arc;
using AwAUI;
using AwAUI.Platform;
using Div = AwAUI.UI.Div;
using Element = AwAUI.UI.Element;
using Node = AwAUI.UI.Node;
using Role = AwAUI.UI.Role;
using Window = AwAUI.UI.Window;

namespace Astra.Desktop.UiTests;

/// <summary>The app's windows and what is drawn over them: chrome, remembered bounds, the update card, menus opened from code, the tray icon's menu.</summary>
public class WindowTests
{
    private static readonly UpdateDialogLabels T = UpdateDialogLabels.For("en");

    private static Window Open(Node content, float width = 1000, float height = 700)
    {
        var window = new Window(new WindowOptions { Size = new Size(width, height) }) { Content = content };
        window.Show();
        return window;
    }

    private static ThemeService Theme(WindowRig rig)
    {
        var theme = new ThemeService(rig.Prefs);
        theme.ApplyInitial();
        return theme;
    }

    // ---- chrome

    [Fact]
    public void The_three_platforms_get_the_electron_shells_chrome()
    {
        // desktop/src/shared/chrome.ts windowChromeOptions: macOS hiddenInset with the traffic lights in the sidebar, Windows hidden +
        // overlay (the shell draws the caption buttons, the toolbar keeps their width free), Linux the system title bar and no drag region.
        var mac = ChromeSpec.For(DesktopOs.MacOS, dark: false);
        Assert.True(mac is { HidesManagedTitleBar: true, NativeTrafficLights: true, HasAppDragRegion: true, SidebarRail: 78, CaptionOverlayWidth: 0 });
        var win = ChromeSpec.For(DesktopOs.Windows, dark: true);
        Assert.True(win is { HidesManagedTitleBar: true, NativeTrafficLights: false, HasAppDragRegion: true, SidebarRail: 68, Background: "#0D0E12" });
        Assert.Equal(ChromeSpec.CaptionButtonsReserve, win.CaptionOverlayWidth);
        Assert.True(3 * ChromeSpec.CaptionButtonWidth <= win.CaptionOverlayWidth);
        Assert.True(ChromeSpec.For(DesktopOs.Linux, dark: false) is { HidesManagedTitleBar: false, HasAppDragRegion: false, Background: "#F4F5F7" });
    }

    [Fact]
    public void The_caption_buttons_carry_their_regions_follow_the_window_state_and_drive_it() => WindowRig.Run(rig =>
    {
        var window = new Window(new WindowOptions { Size = new Size(900, 600), Decorations = WindowDecorations.ExtendClientArea });
        window.Content = new CaptionButtons { Target = window, Theme = Theme(rig) };
        window.Show();
        rig.Pump();
        var buttons = WindowRig.All(window, e => e.Role == Role.Button);
        Assert.Equal(["minimize", "maximize", "close"], buttons.Select(b => b.GetAttribute("data-window-region")));
        Assert.All(buttons, b =>
        {
            Assert.Equal(ChromeSpec.CaptionButtonWidth, b.GetBoundingClientRect().Width, 0.01);
            Assert.Equal(ChromeSpec.Toolbar, b.GetBoundingClientRect().Height, 0.01);
        });

        rig.Click(window, WindowRig.Named(window, "Maximize"));
        Assert.Equal(WindowState.Maximized, window.WindowState);
        rig.Native(window).SendStateChanged(WindowState.Maximized);
        rig.Pump();
        rig.Click(window, WindowRig.Named(window, "Restore"));
        Assert.Equal(WindowState.Normal, window.WindowState);
        rig.Native(window).SendStateChanged(WindowState.Normal);

        // Electron hides the overlay in full screen.
        rig.Native(window).SendStateChanged(WindowState.FullScreen);
        rig.Pump();
        Assert.Empty(WindowRig.All(window, e => e.Role == Role.Button));
        rig.Native(window).SendStateChanged(WindowState.Normal);
        rig.Pump();

        rig.Click(window, WindowRig.Named(window, "Close"));
        Assert.True(window.IsClosed);
    });

    [Fact]
    public void The_main_window_opens_where_it_was_left_and_remembers_where_it_goes() => WindowRig.Run(rig =>
    {
        var screens = rig.Platform.Screens;
        var fresh = WindowChrome.Options(rig.Prefs, screens);
        Assert.Equal(WindowStartupLocation.CenterScreen, fresh.StartupLocation);
        Assert.Equal(new Size((float)WindowBounds.DefaultWidth, (float)WindowBounds.DefaultHeight), fresh.Size);

        var shell = Scenes.BuildShell(Scenes.Fixtures());
        var notice = new UpdateNotice(() => null);
        var window = MainWindow.Create(shell, rig.Prefs, Theme(rig), notice, screens);
        window.Show();
        rig.Pump();
        window.Position = new Point(40, 50);
        window.Resize(new Size(1000, 680));
        rig.Pump();
        WindowChrome.SaveBounds(window, rig.Prefs);
        Assert.Equal(new Box(40, 50, 1000, 680), rig.Prefs.WindowBounds);
        Assert.False(rig.Prefs.WindowMaximized);

        // A maximized window keeps the normal bounds it goes back to.
        window.WindowState = WindowState.Maximized;
        WindowChrome.SaveBounds(window, rig.Prefs);
        Assert.Equal(new Box(40, 50, 1000, 680), rig.Prefs.WindowBounds);
        var again = WindowChrome.Options(rig.Prefs, screens);
        Assert.Equal((WindowStartupLocation.Manual, new Point(40, 50), new Size(1000, 680), WindowState.Maximized), (again.StartupLocation, again.Position!.Value, again.Size, again.State));
        shell.Context.Queries.Dispose();
    });

    // ---- the update card

    [Fact]
    public void The_update_card_sits_in_the_windows_corner_above_an_open_sheet() => WindowRig.Run(rig =>
    {
        Window window = null!;
        var notice = new UpdateNotice(() => window.IsVisible ? window : null);
        window = Open(new Div { Class = "relative h-full w-full", Children = [new KitStage(), new UpdateNoticeLayer { Notice = notice }] });
        rig.Pump();
        rig.Click(window, WindowRig.Named(window, "sheet"));
        rig.Pump(400);
        UpdateCardAction? pressed = null;
        notice.Acted += a => pressed = a;
        notice.Show(UpdateCards.Available(T, new UpdateSummary("", UpdateAction.DesktopDmg, "9.9.9", "notes"), reminder: true));
        rig.Pump();

        Assert.True(notice.InWindow);
        var card = WindowRig.All(window, e => e.Role == Role.Group && e.AriaLabel == notice.Model!.Title)[0];
        var bounds = card.GetBoundingClientRect();
        Assert.Equal(window.ClientSize.Width - UpdateNotice.Gap, bounds.Right, 1.0);
        Assert.Equal(window.ClientSize.Height - UpdateNotice.Gap, bounds.Bottom, 1.0);
        // Above the sheet's scrim: a press on the card's button reaches it.
        rig.Click(window, WindowRig.All(card.Children, e => e.IsFocusable)[^1]);
        Assert.NotNull(pressed);
        notice.Hide();
        Assert.Null(notice.InWindow);
        rig.Pump();
        Assert.DoesNotContain("9.9.9", TestHost.TextOf(window.Host!.Root.RootElement));
    });

    [Fact]
    public void A_running_update_follows_the_window_into_the_corner_window_and_back() => WindowRig.Run(rig =>
    {
        Window window = null!;
        var notice = new UpdateNotice(() => window.IsVisible ? window : null);
        window = Open(new UpdateNoticeLayer { Notice = notice });
        notice.Show(UpdateCards.Progress(T, new UpdateProgress(UpdateStage.Downloading, "9.9.9", 10, 100)));
        rig.Pump();
        Assert.True(notice.InWindow);
        Assert.Null(notice.CornerWindow);

        window.Hide();
        notice.Rehost();
        rig.Pump();
        Assert.False(notice.InWindow);
        var corner = notice.CornerWindow!;
        Assert.True(rig.Native(corner) is { Topmost: true, ShowInTaskbar: false, ShowActivated: false, Decorations: WindowDecorations.None });
        var area = rig.Platform.Screens.Primary.WorkingArea;
        Assert.Equal(area.Right, corner.Position.X + corner.ClientSize.Width, 1.0);
        Assert.Equal(area.Bottom, corner.Position.Y + corner.ClientSize.Height, 1.0);

        // Download ticks keep drawing into the same card wherever it is.
        notice.Show(UpdateCards.Progress(T, new UpdateProgress(UpdateStage.Downloading, "9.9.9", 60, 100)));
        rig.Pump();
        Assert.Same(corner, notice.CornerWindow);
        Assert.Contains("60% · 0.0 / 0.0 MB", TestHost.TextOf(corner.Host!.Root.RootElement));

        window.Show();
        notice.Rehost();
        rig.Pump();
        Assert.True(notice.InWindow);
        Assert.True(corner.IsClosed);
        Assert.Contains("60%", TestHost.TextOf(window.Host!.Root.RootElement));
        notice.Hide();
    });

    [Fact]
    public void The_update_card_draws_its_state_and_reports_its_buttons()
    {
        UpdateCardAction? pressed = null;
        TestHost Card(UpdateCardModel model)
        {
            var host = new TestHost(600, 500);
            host.Mount(new UpdateCardView { Model = model, Acted = a => pressed = a });
            return host;
        }
        using (var host = Card(UpdateCards.Progress(T, new UpdateProgress(UpdateStage.Downloading, "9.9.9", 50, 100))))
        {
            var track = host.All(e => e.Role == Role.ProgressBar)[0];
            Assert.Equal(0.5, track.Children[0].GetBoundingClientRect().Width / track.GetBoundingClientRect().Width, 0.01);
        }
        using (var host = Card(UpdateCards.Progress(T, new UpdateProgress(UpdateStage.Restarting, "9.9.9"))))
            Assert.Single(host.All(e => e.HasClass("kit-sweep")));
        using (var host = Card(UpdateCards.Progress(T, new UpdateProgress(UpdateStage.Failed, "9.9.9", Error: "boom"))))
        {
            Assert.Empty(host.All(e => e.Role == Role.ProgressBar));
            host.Click(UpdateCards.Progress(T, new UpdateProgress(UpdateStage.Failed, "9.9.9", Error: "boom")).Buttons.Single(b => b.Action == UpdateCardAction.Retry).Label);
            Assert.Equal(UpdateCardAction.Retry, pressed);
        }
    }

    [Fact]
    public void Release_notes_are_markdown_and_widen_the_card()
    {
        const string notes = "### 新增\n\n- **Antigravity 桌面端客户端**：在 `settings.json` 中指向网关。\n\n### 修复\n\n- **Docker 镜像**：修复健康检查超时问题。\n";
        using var host = new TestHost(600, 500);
        host.Mount(new UpdateCardView { Model = UpdateCards.Available(UpdateDialogLabels.For("zh"), new UpdateSummary("", UpdateAction.DesktopDmg, "0.14.3116", notes), reminder: true, currentVersion: "0.14.3115") });
        Assert.Equal(UpdateCardView.NotesWidth, host.All(e => e.Role == Role.Group)[0].GetBoundingClientRect().Width, 0.5);
        // Drawn by the Markdown control: two headings and two list entries, no source text.
        Assert.Equal(4, host.All(e => e is AwAUI.UI.DrawingSurfaceElement).Count);
        Assert.DoesNotContain("###", host.Text());
        Assert.Contains("v0.14.3115", host.Text());

        using var compact = new TestHost(600, 500);
        compact.Mount(new UpdateCardView { Model = UpdateCards.Progress(T, new UpdateProgress(UpdateStage.Downloading, "0.14.3116", 10, 100)) });
        Assert.Equal(UpdateCardView.CompactWidth, compact.All(e => e.Role == Role.Group)[0].GetBoundingClientRect().Width, 0.5);
    }

    // ---- toasts and menus

    /// <summary>Toasts and error alerts must draw above an open sheet's scrim and take their own clicks (issue #41).</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Toasts_and_error_alerts_are_above_an_open_sheet(bool error)
    {
        using var host = new TestHost();
        host.Mount(new KitStage());
        host.Click("sheet");
        host.Advance(500);
        var overlays = Overlays.Of(host.Root);
        if (error) overlays.Error("told");
        else overlays.Toast(ToastTone.Success, "told");
        host.Advance(300);
        var label = host.All(e => e.Children.Count == 0 && TestHost.TextOf(e) == "told")[0];
        var hit = host.At(label.GetBoundingClientRect().Center);
        Assert.True(Within(hit, label.Parent!.Parent!), $"covered by {hit?.ClassName}");

        static bool Within(Element? e, Element ancestor)
        {
            for (; e is not null; e = e.Parent) if (e == ancestor) return true;
            return false;
        }
    }

    private static List<TrayMenuItem> TrayMenu()
        => TrayMenuModel.Build(new TrayState(true, 17321, false, [], [], null, null, true), TrayMenuLabels.For("en"), "win32", "1.2.3", MenuLabels.For("en"));

    /// <summary>Windows and Linux: the icon carries the whole tray menu, and a pick runs the tray's action.</summary>
    [Fact]
    public void The_tray_icon_carries_the_menu_and_its_clicks() => WindowRig.Run(rig =>
    {
        var clicks = 0;
        var chosen = new List<TrayMenuAction>();
        using (var tray = new PlatformTrayIcon(rig.Platform.TrayIcons, _ => clicks++))
        {
            var icon = rig.Platform.TrayIcons.Icons.Single();
            var model = TrayMenu();
            tray.SetToolTip("Astra · 1");
            tray.SetMenu(model, chosen.Add);
            Assert.True(icon.IsVisible);
            Assert.NotNull(icon.Icon);
            Assert.Equal("Astra · 1", icon.ToolTip);
            Assert.Equal(model.Count, icon.Menu!.Items.Count);
            icon.RaiseClick();
            Assert.Equal(1, clicks);
            Assert.Equal("Quit Astra", icon.Menu.Items[^1].Text);
            icon.Menu.Items[^1].RaiseClick();
            Assert.Equal(TrayMenuVerb.Quit, Assert.Single(chosen).Verb);
        }
    });

    /// <summary>The same menu opened by the app in the panel's window (the "more" button on Windows and Linux).</summary>
    [Fact]
    public void The_tray_menu_opens_inside_a_window_and_closes_after_a_pick_or_a_press_beside_it() => WindowRig.Run(rig =>
    {
        var window = Open(new PopupMenuHost(), 380, 600);
        rig.Pump();
        var chosen = new List<TrayMenuAction>();
        var closed = ContextMenus.ShowTrayMenuAsync(TrayMenu(), window.Host!.Root, chosen.Add);
        rig.Pump();
        var lines = WindowRig.All(window, e => e.Role == Role.MenuItem);
        Assert.Equal(TrayMenu().Count(i => i.Kind != TrayMenuItemKind.Separator), lines.Count);
        Assert.All(lines, l => Assert.True(l.GetBoundingClientRect().Width > 100));
        rig.Click(window, WindowRig.Named(window, "Quit Astra"));
        Assert.Equal(TrayMenuVerb.Quit, Assert.Single(chosen).Verb);
        Assert.True(closed.IsCompleted);
        Assert.Empty(WindowRig.All(window, e => e.Role == Role.MenuItem));

        closed = ContextMenus.ShowTrayMenuAsync(TrayMenu(), window.Host!.Root, chosen.Add);
        rig.Pump();
        rig.Key(window, PhysicalKey.Escape, "Escape");
        Assert.True(closed.IsCompleted);
        Assert.Single(chosen);
    });

    /// <summary>The tray panel's window: beside the icon, on top, out of the taskbar, gone when it loses the focus.</summary>
    [Fact]
    public void The_tray_popup_opens_at_the_icon_follows_its_content_and_hides_on_blur() => WindowRig.Run(rig =>
    {
        var popup = new TrayPopup(new Div { Children = ["panel"] });
        var shown = new List<bool>();
        popup.VisibilityChanged += shown.Add;
        var area = rig.Platform.Screens.Primary.WorkingArea;
        popup.Toggle(new ScreenRect(area.Right - 60, area.Y, 24, 22));
        rig.Pump();
        var native = rig.Native(popup.Window);
        Assert.True(native is { Topmost: true, ShowInTaskbar: false, Decorations: WindowDecorations.None, IsVisible: true });
        Assert.Equal(TrayPanelLayout.Width, popup.Window.ClientSize.Width, 0.5);
        Assert.InRange(popup.Window.Position.X + popup.Window.ClientSize.Width, area.X, area.Right);

        popup.SetContentHeight(333);
        rig.Pump();
        Assert.Equal(333, popup.Window.ClientSize.Height, 1.0);

        native.SendActivated(true);
        native.SendActivated(false);
        Assert.False(popup.IsVisible);
        // The click on the icon that took the focus away is the same click: it must not open the panel again.
        popup.Toggle(null);
        Assert.False(popup.IsVisible);
        Assert.Equal([true, false], shown);

        // The OS close box hides it as well.
        rig.Pump((int)TrayPanelLayout.ReopenGuard.TotalMilliseconds + 50);
        popup.Toggle(null);
        Assert.True(popup.IsVisible);
        popup.Window.Close();
        Assert.False(popup.IsVisible);
        Assert.False(popup.Window.IsClosed);
    });

    /// <summary>Issue #15: a select sized to its value opened a menu exactly as narrow, and every model name in it was cut off.</summary>
    [Theory]
    [InlineData("justify-start")]
    [InlineData("justify-end")]
    public void A_narrow_select_opens_a_menu_wide_enough_for_long_names(string side)
    {
        using var host = new TestHost(900, 600);
        var options = new[] { "", "deepseek-ai/DeepSeek-V3.1-Terminus", "kimi-k2-0905-preview" }.Select(m => (m, m.Length == 0 ? "不设置" : m));
        host.Mount(new Div { Class = $"flex flex-row p-6 {side}", Children = [Ui.Choice(options, "", _ => { }, 100, "model"), new OverlayHost()] });
        host.Click("model");
        host.Advance(300);
        var option = host.All(e => e.Role == Role.Option && TestHost.TextOf(e).StartsWith("deepseek", StringComparison.Ordinal))[0];
        var menu = option.GetBoundingClientRect();
        Assert.True(menu.Width > 220, $"menu {menu.Width}");
        Assert.True(menu.X >= 0 && menu.Right <= 900, $"menu {menu}");
    }
}
