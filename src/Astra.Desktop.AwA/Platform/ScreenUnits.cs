using AwAUI;
using AwAUI.Platform;

namespace Astra.Desktop.Platform;

/// <summary>Coordinates between the two spaces the app meets: AwAUI's logical DIPs and the OS's screen units (physical pixels, on macOS points).</summary>
internal static class ScreenUnits
{
    /// <summary>Screen units per DIP on <paramref name="screen"/> (macOS points are DIPs; its <c>Scaling</c> is the Retina factor).</summary>
    public static double Scale(Screen? screen) => OperatingSystem.IsMacOS() || screen is not { Scaling: > 0 } ? 1 : screen.Scaling;

    /// <summary>A screen's rectangle in screen units.</summary>
    public static Box ToUnits(Rect dips, double scale) => new(dips.X * scale, dips.Y * scale, dips.Width * scale, dips.Height * scale);

    /// <summary>The screen under a point given in screen units.</summary>
    public static Screen? At(IEnumerable<Screen> screens, double x, double y) => screens.FirstOrDefault(s =>
    {
        var b = ToUnits(s.Bounds, Scale(s));
        return x >= b.X && x < b.X + b.Width && y >= b.Y && y < b.Y + b.Height;
    });
}
