using Astra.Desktop.Platform;
using Astra.Desktop.Platform.Tray;
using Astra.Desktop.Shell;
using Astra.Desktop.Theme;
using Astra.Desktop.Views;
using AwAUI.Imaging;
using AwAUI.Platform;

namespace Astra.Desktop;

/// <summary>
/// The main window. Size, minimum size, remembered bounds and the macOS / Windows chrome are the Electron window's (desktop/src/main.ts,
/// desktop/src/shared/chrome.ts), applied by <see cref="WindowChrome"/> (plan §22).
/// </summary>
public static class MainWindow
{
    /// <summary>Makes the window (not shown yet).</summary>
    /// <param name="shell">The shell.</param>
    /// <param name="prefs">Where its bounds are kept.</param>
    /// <param name="theme">The theme its frame follows.</param>
    /// <param name="notice">The update card it shows while it is on screen.</param>
    /// <param name="screens">The displays, to check the remembered bounds against.</param>
    public static Window Create(ShellViewModel shell, DesktopPrefs prefs, ThemeService theme, UpdateNotice notice, Screens? screens)
    {
        var options = WindowChrome.Options(prefs, screens);
        // macOS shows no window icon (the Dock's comes from the bundle).
        if (!OperatingSystem.IsMacOS()) options.Icon = PngCodec.Decode(AppAssets.Bytes("logo.png"));
        var window = new Window(options);
        window.Content = new MainRoot { Shell = shell, Notice = notice, Target = window, Theme = theme };
        WindowChrome.Attach(window, prefs, theme);
        return window;
    }
}

/// <summary>What the main window draws: the shell, the menus opened from code, the update card, and on Windows the caption buttons.</summary>
public sealed partial class MainRoot : Component
{
    /// <summary>The shell.</summary>
    public ShellViewModel Shell { get; set; } = null!;

    /// <summary>The update card.</summary>
    public UpdateNotice Notice { get; set; } = null!;

    /// <summary>The window.</summary>
    public Window Target { get; set; } = null!;

    /// <summary>The theme.</summary>
    public ThemeService Theme { get; set; } = null!;

    /// <inheritdoc />
    protected override Node Build() => new Div
    {
        Class = "relative h-full w-full",
        Children =
        [
            new ShellView { Shell = Shell },
            WindowChrome.DrawsCaptionButtons ? new CaptionButtons { Target = Target, Theme = Theme } : null,
            new PopupMenuHost(),
            new UpdateNoticeLayer { Notice = Notice },
        ],
    };
}
