namespace Astra.Desktop.Platform;

/// <summary>One radial color field (kept for API compatibility; minimalist Calm Flat uses a solid canvas).</summary>
public readonly record struct WallpaperLayer(double CenterX, double CenterY, double RadiusX, double RadiusY, uint Argb);

/// <summary>Sidebar material colors as straight ARGB values.</summary>
public readonly record struct GlassColors(uint Tint, uint Edge, uint Highlight, uint Shadow);

/// <summary>
/// Pure Slate palette and Calm Flat shell colors (matching web/src/styles/index.css), computed with no Avalonia dependency.
/// </summary>
public static class WallpaperPalette
{
    /// <summary>Where radial gradient stops would fade out (retained for compatibility).</summary>
    public const double FadeStop = 0.72;

    /// <summary>Unified minimalist canvas background: Pure Slate light #F4F5F7 / dark #0D0E12.</summary>
    public static uint Canvas(bool dark) => dark ? 0xFF0D0E12u : 0xFFF4F5F7u;

    /// <summary>Minimalist canvas has no colored wallpaper blobs.</summary>
    public static IReadOnlyList<WallpaperLayer> Layers(uint accentRgb, bool dark) => [];

    /// <summary>Frameless Calm Flat sidebar blends directly into the canvas (no floating glass chrome).</summary>
    public static GlassColors Glass(bool dark) => new(0x00000000u, 0x00000000u, 0x00000000u, 0x00000000u);

    /// <summary>Sidebar footer card fill: pure elevated surface (#FFFFFF light / #171A21 dark).</summary>
    public static uint StatusCardFill(bool dark) => dark ? 0xFF171A21u : 0xFFFFFFFFu;

    /// <summary>Sidebar active row fill: #FFFFFF light / #1B1E26 dark.</summary>
    public static uint NavActiveFill(bool dark) => dark ? 0xFF1B1E26u : 0xFFFFFFFFu;

    /// <summary>Sidebar active row subtle edge.</summary>
    public static uint NavActiveBorder(bool dark) => dark ? 0x12FFFFFFu : 0x0C0F172Au;

    /// <summary>Sidebar active row gentle elevation shadow.</summary>
    public static uint NavActiveShadow(bool dark) => dark ? 0x3D000000u : 0x100F172Au;

    /// <summary>Calm Flat card whisper-soft edge.</summary>
    public static uint CardBorder(bool dark) => dark ? 0x0FFFFFFFu : 0x0D121418u;

    /// <summary>Calm Flat card subtle drop shadow.</summary>
    public static uint CardShadow(bool dark) => dark ? 0x3D000000u : 0x0A0F172Au;

    public static uint WithAlpha(uint rgb, double alpha)
        => ((uint)Math.Round(Math.Clamp(alpha, 0, 1) * 255) << 24) | (rgb & 0xFFFFFF);

    /// <summary>"#rrggbb" to 0xRRGGBB; null when malformed.</summary>
    public static uint? ParseHex(string? hex)
    {
        if (hex is not { Length: 7 } || hex[0] != '#') return null;
        return uint.TryParse(hex.AsSpan(1), System.Globalization.NumberStyles.HexNumber, null, out var v) ? v : null;
    }

    /// <summary>Rotates an sRGB color's OKLCH hue by <paramref name="degrees"/>, keeping lightness and chroma (clamped into sRGB).</summary>
    public static uint RotateHue(uint rgb, double degrees)
    {
        var r = ToLinear(((rgb >> 16) & 0xFF) / 255.0);
        var g = ToLinear(((rgb >> 8) & 0xFF) / 255.0);
        var b = ToLinear((rgb & 0xFF) / 255.0);
        var l = Math.Cbrt(0.4122214708 * r + 0.5363325363 * g + 0.0514459929 * b);
        var m = Math.Cbrt(0.2119034982 * r + 0.6806995451 * g + 0.1073969566 * b);
        var s = Math.Cbrt(0.0883024619 * r + 0.2817188376 * g + 0.6299787005 * b);
        var lightness = 0.2104542553 * l + 0.7936177850 * m - 0.0040720468 * s;
        var a = 1.9779984951 * l - 2.4285922050 * m + 0.4505937099 * s;
        var bb = 0.0259040371 * l + 0.7827717662 * m - 0.8086757660 * s;
        var chroma = Math.Sqrt(a * a + bb * bb);
        var hue = Math.Atan2(bb, a) + degrees * Math.PI / 180;
        a = chroma * Math.Cos(hue);
        bb = chroma * Math.Sin(hue);
        var l2 = lightness + 0.3963377774 * a + 0.2158037573 * bb;
        var m2 = lightness - 0.1055613458 * a - 0.0638541728 * bb;
        var s2 = lightness - 0.0894841775 * a - 1.2914855480 * bb;
        l2 = l2 * l2 * l2;
        m2 = m2 * m2 * m2;
        s2 = s2 * s2 * s2;
        var lr = 4.0767416621 * l2 - 3.3077115913 * m2 + 0.2309699292 * s2;
        var lg = -1.2684380046 * l2 + 2.6097574011 * m2 - 0.3413193965 * s2;
        var lb = -0.0041960863 * l2 - 0.7034186147 * m2 + 1.7076147010 * s2;
        return (ToByte(lr) << 16) | (ToByte(lg) << 8) | ToByte(lb);
    }

    private static double ToLinear(double c) => c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);

    private static uint ToByte(double linear)
    {
        var c = Math.Clamp(linear, 0, 1);
        c = c <= 0.0031308 ? c * 12.92 : 1.055 * Math.Pow(c, 1 / 2.4) - 0.055;
        return (uint)Math.Round(Math.Clamp(c, 0, 1) * 255);
    }
}
