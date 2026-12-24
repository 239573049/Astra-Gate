using System.Globalization;
using Astra.Desktop.Core.Shell;
using Astra.Desktop.Platform;

namespace Astra.Desktop.Theme;

/// <summary>
/// The web's look over Arc's theme (web/src/styles/index.css, "Calm Flat" × "Pure Slate"): the palette, the 9 / 14 / 18 corner radii, the
/// 28 / 32 / 36 controls and the 11–13–14–15–18 type scale, as overrides of Arc's CSS custom properties plus the kit's own (<c>--kit-*</c>,
/// read by Styles/app.css). Light and dark need different values, so an appearance and its overrides are always applied together.
/// </summary>
public static class ThemeTokens
{
    /// <summary>The web's sans stack: the system's own UI font, then the system's CJK font.</summary>
    public const string FontStack = "Inter, -apple-system, \"Segoe UI\", \"PingFang SC\", \"Microsoft YaHei\", \"Noto Sans CJK SC\", sans-serif";

    /// <summary>The web's mono stack.</summary>
    public const string MonoStack = "\"SF Mono\", ui-monospace, Menlo, \"Cascadia Mono\", Consolas, \"DejaVu Sans Mono\", monospace";

    private static readonly (string Name, string Value)[] Metrics =
    [
        ("--arc-radius-control", "9px"), ("--arc-radius-panel", "14px"), ("--arc-radius-surface", "18px"),
        ("--arc-control-sm", "28px"), ("--arc-control-md", "32px"), ("--arc-control-lg", "36px"),
        ("--arc-btn-px-sm", "12px"), ("--arc-btn-px-md", "16px"), ("--arc-btn-px-lg", "20px"),
        ("--arc-type-xs", "11px"), ("--arc-type-sm", "13px"), ("--arc-type-base", "14px"), ("--arc-type-lg", "15px"), ("--arc-type-xl", "18px"),
        ("--kit-font", FontStack), ("--kit-font-mono", MonoStack),
    ];

    private static readonly (string Name, string Value)[] Light =
    [
        ("--arc-success", "#16a34a"), ("--arc-warning", "#d97706"), ("--arc-danger", "#dc2626"), ("--arc-surface", "#ffffff"),
        ("--arc-foreground", "#121418"), ("--arc-text-secondary", "#5f6673"), ("--arc-text-muted", "#9299a6"),
        ("--arc-border", "#12141812"), ("--arc-border-subtle", "#1214180c"), ("--arc-border-strong", "#dde0e7"), ("--arc-surface-muted", "#1214180b"),
        ("--arc-background", "#f4f5f7"), ("--arc-surface-raised", "#ffffff"),
        ("--kit-control-selected", "#ffffff"), ("--kit-menu", "#ffffff"), ("--kit-menu-edge", "#dde0e7"), ("--kit-menu-hover", "#1214180c"),
    ];

    private static readonly (string Name, string Value)[] Dark =
    [
        ("--arc-success", "#22c55e"), ("--arc-warning", "#f59e0b"), ("--arc-danger", "#ef4444"), ("--arc-surface", "#171a21"),
        ("--arc-foreground", "#eff1f5"), ("--arc-text-secondary", "#9198a6"), ("--arc-text-muted", "#5e6575"),
        ("--arc-border", "#ffffff13"), ("--arc-border-subtle", "#ffffff0c"), ("--arc-border-strong", "#2c313e"), ("--arc-surface-muted", "#ffffff0e"),
        ("--arc-background", "#0d0e12"), ("--arc-surface-raised", "#1c2029"),
        ("--kit-control-selected", "#262b36"), ("--kit-menu", "#1c2029"), ("--kit-menu-edge", "#2c313e"), ("--kit-menu-hover", "#ffffff14"),
    ];

    /// <summary>Puts one appearance on Arc's theme: light / dark, the accent (Arc derives its palette from it) and the web's values.</summary>
    public static void Describe(ArcThemeBuilder t, bool dark, string accentHex)
    {
        t.Appearance(dark ? ArcAppearance.Dark : ArcAppearance.Light).Accent(accentHex);
        foreach (var (name, value) in Metrics) t.CssVariable(name, value);
        foreach (var (name, value) in dark ? Dark : Light) t.CssVariable(name, value);
        t.CssVariable("--kit-accent", accentHex)
            .CssVariable("--kit-on-accent", AccentMath.OnAccent(accentHex))
            .CssVariable("--kit-nav-active", Css(WallpaperPalette.NavActiveFill(dark)))
            .CssVariable("--kit-nav-edge", Css(WallpaperPalette.NavActiveBorder(dark)))
            .CssVariable("--kit-shadow-nav", $"0 1px 3px {Css(WallpaperPalette.NavActiveShadow(dark))}")
            .CssVariable("--kit-shadow-card", $"0 1px {(dark ? 10 : 6)}px {Css(WallpaperPalette.CardShadow(dark))}");
    }

    /// <summary>One of the appearance's overridden colors by its token name (<c>"--arc-success"</c>), for code that paints by hand.</summary>
    public static string Value(string name, bool dark)
    {
        foreach (var (n, value) in dark ? Dark : Light)
            if (n == name) return value;
        throw new ArgumentException($"No palette entry {name}.", nameof(name));
    }

    /// <summary>A straight 0xAARRGGBB color as CSS <c>#rrggbbaa</c>.</summary>
    public static string Css(uint argb) => string.Create(CultureInfo.InvariantCulture, $"#{argb & 0xFFFFFF:x6}{argb >> 24:x2}");
}
