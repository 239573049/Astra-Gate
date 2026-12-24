using Astra.Desktop.Components.Tray;
using Astra.Desktop.Core.Tray;
using AwAUI;
using AwAUI.Platform;
using AwAUI.UI;

namespace Astra.Desktop.Platform.Tray;

/// <summary>
/// The tray panel's window (desktop/src/trayPanel.ts <c>TrayPanel</c>; plan inventory GAP-7): frameless, transparent (the card draws its own rounded
/// background), always on top, out of the taskbar, positioned next to the tray icon, sized to its content and hidden again when it loses focus.
/// </summary>
internal sealed class TrayPopup
{
    private readonly Window _window;
    private ScreenRect? _anchor;
    private double _contentHeight = TrayPanelLayout.DefaultHeight;
    private DateTime _hiddenAt;
    private int _blurHolds;
    private bool _placeQueued;

    /// <param name="content">The panel (<see cref="TrayPopupRoot"/>).</param>
    public TrayPopup(Node content)
    {
        _window = new Window(new WindowOptions
        {
            Title = "Astra",
            Size = new Size((float)TrayPanelLayout.Width, (float)_contentHeight),
            Resizable = false,
            ShowInTaskbar = false,
            Topmost = true,
            Decorations = WindowDecorations.None,
            TransparentBackground = true,
        })
        { Content = content };
        _window.Deactivated += _ =>
        {
            if (_blurHolds == 0) HidePanel();
        };
        _window.Opened += _ =>
        {
            if (_window.Host is not { } host) return;
            // An open menu in the panel closes first (it takes the key itself).
            host.Root.Input.PreviewKeyDown += e =>
            {
                if (e.Key != "Escape" || PopupMenus.Of(host.Root).Current.Peek() is not null) return;
                e.PreventDefault();
                HidePanel();
            };
        };
        // The close box of the OS (Alt+F4) hides like the panel's own close button; the app quits only from Quit.
        _window.ClosingRequested += e =>
        {
            if (e.Reason == WindowCloseReason.ApplicationShutdown) return;
            e.Cancel = true;
            HidePanel();
        };
    }

    /// <summary>The panel became visible / hidden (the presenter refreshes and resets the tab on show).</summary>
    public event Action<bool>? VisibilityChanged;

    /// <summary>The window.</summary>
    public Window Window => _window;

    /// <summary>What it draws, once it was shown.</summary>
    public UIRoot? Root => _window.Host?.Root;

    public bool IsVisible => _window.IsVisible;

    /// <summary>Opens the panel at the icon, or closes it when it is open (a click right after a blur-hide is the same click: ignored).</summary>
    public void Toggle(ScreenRect? anchor)
    {
        if (IsVisible)
        {
            HidePanel();
            return;
        }
        if (DateTime.UtcNow - _hiddenAt < TrayPanelLayout.ReopenGuard) return;
        ShowPanel(anchor);
    }

    /// <param name="anchor">The icon (or the cursor) in screen units.</param>
    public void ShowPanel(ScreenRect? anchor)
    {
        _anchor = anchor;
        Place();
        _window.Show();
        // Once more: before its first showing the window has no screen of its own to place it on.
        Place();
        if (OperatingSystem.IsMacOS() && _window.TryGetPlatformHandle() is { } handle)
        {
            MacApp.JoinAllSpaces(handle.Handle);
            MacApp.Activate();
            MacApp.MakeKey(handle.Handle);
        }
        _window.Activate();
        VisibilityChanged?.Invoke(true);
    }

    public void HidePanel()
    {
        if (!IsVisible) return;
        _hiddenAt = DateTime.UtcNow;
        if (Root is { } root) PopupMenus.Of(root).Close();
        _window.Hide();
        VisibilityChanged?.Invoke(false);
    }

    /// <summary>The content reports its height; the window follows and stays next to the icon.</summary>
    public void SetContentHeight(double height)
    {
        _contentHeight = height;
        if (_placeQueued) return;
        // Deferred: this is reported from inside a layout pass.
        _placeQueued = true;
        UiThread.Post(() =>
        {
            _placeQueued = false;
            if (!_window.IsClosed) Place();
        });
    }

    /// <summary>Keeps the panel open while a menu popped from it (which takes focus) is up.</summary>
    public async Task<T> HoldOpenAsync<T>(Func<Task<T>> pending)
    {
        _blurHolds++;
        try
        {
            return await pending();
        }
        finally
        {
            _blurHolds--;
            if (IsVisible) _window.Activate();
        }
    }

    private void Place()
    {
        var screens = _window.Screens ?? Application.Current?.Platform.Screens;
        if (screens is not { All.Count: > 0 }) return;
        var screen = (_anchor is { } a ? ScreenUnits.At(screens.All, a.X, a.Y) : null) ?? screens.Primary;
        var scale = ScreenUnits.Scale(screen);
        var work = ScreenUnits.ToUnits(screen.WorkingArea, scale);
        // No icon bounds and no cursor (Linux): the top right corner, where most desktops keep their indicators.
        var at = _anchor ?? new ScreenRect(work.X + work.Width - TrayPanelLayout.Width * scale / 2, work.Y, 0, 0);
        var bounds = TrayPanelLayout.Bounds(at, new ScreenRect(work.X, work.Y, work.Width, work.Height), TrayPanelLayout.Width * scale, _contentHeight * scale);
        _window.Resize(new Size((float)(bounds.Width / scale), (float)(bounds.Height / scale)));
        _window.Position = new Point((float)(bounds.X / scale), (float)(bounds.Y / scale));
    }
}

/// <summary>What the popup window draws: the panel, and the toasts and menus over it.</summary>
public sealed partial class TrayPopupRoot : Component
{
    /// <summary>What drives the panel.</summary>
    public TrayPanelPresenter Presenter { get; set; } = null!;

    /// <inheritdoc />
    protected override Node Build() => new Div
    {
        Class = "flex h-full w-full flex-col overflow-hidden text-[13px] leading-[1.45] text-foreground",
        Children = [new TrayPanel { Presenter = Presenter }, new OverlayHost(), new PopupMenuHost()],
    };
}
