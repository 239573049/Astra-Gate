using Astra.Desktop.Theme;
using AwAUI;
using AwAUI.Platform;

namespace Astra.Desktop.Platform;

/// <summary>
/// Applies the platform's window chrome (<see cref="ChromeSpec"/>) and the remembered bounds to the main window: macOS keeps its traffic lights over a
/// hidden title bar, Windows draws its caption buttons over the toolbar's right end (<see cref="CaptionButtons"/>), Linux keeps the system title bar. A drag
/// region moves the window; the controls in it keep their clicks.
/// </summary>
public static class WindowChrome
{
    private static readonly TimeSpan SaveDelay = TimeSpan.FromMilliseconds(800);

    /// <summary>This platform's chrome.</summary>
    public static ChromeSpec Spec { get; } = ChromeSpec.For(ChromeSpec.CurrentOs(), dark: false);

    /// <summary>Whether <paramref name="window"/> has the native traffic lights over its content (a headless host has no window, so no lights).</summary>
    public static bool HasTrafficLights(Window? window) => Spec.NativeTrafficLights && window is { Decorations: WindowDecorations.ExtendClientArea };

    /// <summary>Whether the app draws the caption buttons itself.</summary>
    public static bool DrawsCaptionButtons => Spec.Os == DesktopOs.Windows && Spec.HidesManagedTitleBar;

    /// <summary>Makes empty areas of <paramref name="node"/> move the window where the app draws under the title bar.</summary>
    public static void MarkDragRegion(ElementNode node)
    {
        if (Spec.HasAppDragRegion) node.Attributes["data-window-region"] = "caption";
    }

    /// <summary>The main window's options: size and place from the last run when that still fits a screen, else the default size, centered.</summary>
    public static WindowOptions Options(DesktopPrefs prefs, Screens? screens)
    {
        var options = new WindowOptions
        {
            Title = "Astra",
            Size = new Size((float)WindowBounds.DefaultWidth, (float)WindowBounds.DefaultHeight),
            MinWidth = WindowBounds.MinWidth,
            MinHeight = WindowBounds.MinHeight,
            StartupLocation = WindowStartupLocation.CenterScreen,
            Decorations = Spec.HidesManagedTitleBar || Spec.NativeTrafficLights ? WindowDecorations.ExtendClientArea : WindowDecorations.System,
        };
        if (prefs.WindowBounds is not { } saved || screens is null) return options;
        var areas = screens.All.Select(s => ScreenUnits.ToUnits(s.WorkingArea, ScreenUnits.Scale(s))).ToList();
        if (WindowBounds.Restorable(saved, areas) is not { } bounds || !WindowBounds.FitsDisplay(bounds, areas)) return options;
        // Prefs hold screen units (Save below); the window's place and size are DIPs.
        var scale = ScreenUnits.Scale(ScreenUnits.At(screens.All, bounds.X, bounds.Y) ?? screens.Primary);
        var (width, height) = WindowBounds.FromScreenUnits(bounds.Width, bounds.Height, scale);
        var size = WindowBounds.ClampToMinimum(bounds with { Width = width, Height = height });
        options.StartupLocation = WindowStartupLocation.Manual;
        options.Position = new Point((float)(bounds.X / scale), (float)(bounds.Y / scale));
        options.Size = new Size((float)size.Width, (float)size.Height);
        if (prefs.WindowMaximized) options.State = WindowState.Maximized;
        return options;
    }

    /// <summary>Follows the theme with the window's own surface and frame, places the traffic lights and remembers the bounds.</summary>
    public static void Attach(Window window, DesktopPrefs prefs, ThemeService theme)
    {
        // The solid color until the first layout, and where a resize outruns it: the window is never white in the dark theme.
        void Paint()
        {
            window.Theme = theme.IsDark ? WindowTheme.Dark : WindowTheme.Light;
            if (window.Host is { } host) host.ClearColor = Color.Parse(ChromeSpec.ThemeBackground(theme.IsDark));
        }
        window.Theme = theme.IsDark ? WindowTheme.Dark : WindowTheme.Light;
        theme.AppearanceChanged += Paint;
        window.Closed += _ => theme.AppearanceChanged -= Paint;
        window.Opened += _ =>
        {
            Paint();
            if (Spec.NativeTrafficLights && OperatingSystem.IsMacOS()) MacTrafficLights.Install(window, Spec.TrafficLightX, Spec.TrafficLightY, ChromeSpec.TrafficLightSpacing);
            TrackBounds(window, prefs);
        };
    }

    private static void TrackBounds(Window window, DesktopPrefs prefs)
    {
        IDisposable? pending = null;
        var size = window.ClientSize;
        void Changed()
        {
            if (!window.IsVisible) return;
            pending?.Dispose();
            pending = UiThread.After(SaveDelay, () => SaveBounds(window, prefs));
        }
        window.PositionChanged += _ => Changed();
        window.StateChanged += _ => Changed();
        window.ClosingRequested += _ => SaveBounds(window, prefs);
        if (window.Host is not { } host) return;
        // There is no event for a new size; every new size is drawn.
        host.FrameCompleted += _ =>
        {
            if (window.ClientSize == size) return;
            size = window.ClientSize;
            Changed();
        };
    }

    /// <summary>Remembers where the window is (normal bounds only, Electron's getNormalBounds: a maximized or full-screen window must not overwrite them).</summary>
    internal static void SaveBounds(Window window, DesktopPrefs prefs)
    {
        if (window.IsClosed || !window.IsVisible || window.WindowState == WindowState.Minimized) return;
        if (window.WindowState == WindowState.Normal)
        {
            var scale = ScreenUnits.Scale(window.CurrentScreen);
            var (width, height) = WindowBounds.ToScreenUnits(window.ClientSize.Width, window.ClientSize.Height, scale);
            prefs.WindowBounds = new Box(Math.Round(window.Position.X * scale), Math.Round(window.Position.Y * scale), Math.Round(width), Math.Round(height));
        }
        if (prefs.WindowBounds is null) return;
        prefs.WindowMaximized = window.WindowState is WindowState.Maximized or WindowState.FullScreen;
        prefs.Save();
    }
}
