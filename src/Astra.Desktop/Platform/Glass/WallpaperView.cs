using Astra.Desktop.Theme;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Styling;

namespace Astra.Desktop.Platform.Glass;

/// <summary>
/// The web's minimalist matte <c>.wallpaper</c> canvas (Pure Slate #F4F5F7 light / #0D0E12 dark): clean solid fill with zero visual noise.
/// </summary>
public sealed class WallpaperView : Control
{
    private ThemeService? _theme;

    public WallpaperView() => IsHitTestVisible = false;

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _theme = AppServices.Current.Theme;
        _theme.AppearanceChanged += OnChanged;
        ActualThemeVariantChanged += OnVariantChanged;
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        if (_theme is not null) _theme.AppearanceChanged -= OnChanged;
        ActualThemeVariantChanged -= OnVariantChanged;
    }

    private void OnChanged() => InvalidateVisual();

    private void OnVariantChanged(object? sender, EventArgs e) => InvalidateVisual();

    public override void Render(DrawingContext context)
    {
        var dark = ActualThemeVariant == ThemeVariant.Dark;
        context.FillRectangle(new SolidColorBrush(Color.FromUInt32(WallpaperPalette.Canvas(dark))), new Rect(Bounds.Size));
    }
}
