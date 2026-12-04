using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Styling;
using Astra.Desktop.Components.Kit;
using Astra.Desktop.Platform;
using TKCode.Arc.DesignTokens;

namespace Astra.Desktop.Components.Tokens;

/// <summary>
/// The web's <c>.card</c> utility (Calm Flat × Pure Slate): opaque elevated surface (#FFFFFF light / #171A21 dark),
/// a whisper-soft 0.5px edge, 14px panel radius and clipped corners.
/// </summary>
public sealed class CardPanel : Border
{
    /// <summary>A card around <paramref name="child"/> with <paramref name="padding"/> inside (web <c>p-5</c> = 20, <c>px-4 py-3</c> = 16 / 12).</summary>
    public CardPanel(Control? child = null, Thickness? padding = null)
    {
        BorderThickness = new Thickness(0.5);
        ClipToBounds = true;
        Padding = padding ?? default;
        Child = child;
        ApplyTheme(null);
        ActualThemeVariantChanged += (_, _) => ApplyTheme(ActualThemeVariant);
        this.Token(CornerRadiusProperty, ArcDesignTokenKind.RadiusPanel);
    }

    private void ApplyTheme(ThemeVariant? theme)
    {
        Background = SurfaceBrush(theme);
        BorderBrush = CardBorderBrush(theme);
    }

    /// <summary>Calm Flat × Pure Slate card surface: #FFFFFF light / #171A21 dark.</summary>
    public static IBrush SurfaceBrush(ThemeVariant? theme) => theme == ThemeVariant.Dark
        ? new SolidColorBrush(Color.FromRgb(0x17, 0x1A, 0x21))
        : new SolidColorBrush(Color.FromRgb(0xFF, 0xFF, 0xFF));

    /// <summary>Calm Flat whisper-soft card edge.</summary>
    public static IBrush CardBorderBrush(ThemeVariant? theme)
        => new SolidColorBrush(Color.FromUInt32(WallpaperPalette.CardBorder(theme == ThemeVariant.Dark)));

    /// <summary>The web's <c>--surface-muted</c> hover / track tint.</summary>
    public static IBrush SurfaceMutedBrush(ThemeVariant? theme) => theme == ThemeVariant.Dark
        ? new SolidColorBrush(Color.FromArgb(14, 255, 255, 255))
        : new SolidColorBrush(Color.FromArgb(11, 0x12, 0x14, 0x18));

    /// <summary>Keeps <paramref name="border"/>'s background on <paramref name="brush"/> of its current theme.</summary>
    public static T Themed<T>(T border, Func<ThemeVariant?, IBrush> brush) where T : Border
    {
        border.Background = brush(null);
        border.ActualThemeVariantChanged += (_, _) => border.Background = brush(border.ActualThemeVariant);
        return border;
    }

    /// <summary>The web's <c>p-5</c> section card.</summary>
    public static CardPanel Section(Control child) => new(child, new Thickness(20));
}
