using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Styling;
using Astra.Desktop.Platform;

namespace Astra.Desktop.Components.Requests;

/// <summary>
/// The web's Calm Flat × Pure Slate content material (web/src/styles/index.css): opaque elevated surface
/// (#FFFFFF light / #171A21 dark) with a whisper-soft edge.
/// </summary>
public static class WebMaterial
{
    /// <summary><c>--surface</c> for the theme.</summary>
    public static Color Surface(bool dark) => dark ? Color.FromRgb(0x17, 0x1A, 0x21) : Color.FromRgb(0xFF, 0xFF, 0xFF);

    /// <summary><c>--card-border</c> for the theme.</summary>
    public static Color Separator(bool dark) => Color.FromUInt32(WallpaperPalette.CardBorder(dark));

    /// <summary>Gives <paramref name="border"/> the material's background (and, with <paramref name="edge"/>, its border colour), following theme changes.</summary>
    public static T Apply<T>(T border, bool edge = true) where T : Border
    {
        void Paint()
        {
            var dark = border.ActualThemeVariant == ThemeVariant.Dark;
            border.Background = new SolidColorBrush(Surface(dark));
            if (edge) border.BorderBrush = new SolidColorBrush(Separator(dark));
        }
        Paint();
        border.ActualThemeVariantChanged += (_, _) => Paint();
        return border;
    }
}
