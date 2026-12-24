using AwAUI;
using AwAUI.Graphics;
using AwAUI.Imaging;

namespace Astra.Desktop.Platform;

/// <summary>
/// The macOS Dock shows an icon image as is: the rounded corners and the margin of the system's icon grid have to be in the picture
/// (1024 canvas, 824 square, ~22% radius), unlike a bundle's .icns which the artwork already shapes the same way.
/// </summary>
internal static class DockIcon
{
    private const int Canvas = 1024, Body = 824, Radius = 185;

    /// <summary>PNG bytes of <paramref name="logo"/> (a PNG) clipped to a rounded square on a transparent canvas.</summary>
    public static byte[] Render(byte[] logo)
    {
        var source = PngCodec.Decode(logo);
        var from = source.ToRgbaUnpremultiplied();
        var (width, height) = (source.Size.Width, source.Size.Height);
        var to = new byte[Canvas * Canvas * 4];
        const int offset = (Canvas - Body) / 2;
        for (var y = 0; y < Body; y++)
        {
            for (var x = 0; x < Body; x++)
            {
                var inside = Coverage(x + 0.5, y + 0.5);
                if (inside <= 0) continue;
                var at = ((y + offset) * Canvas + x + offset) * 4;
                Sample((x + 0.5) * width / Body - 0.5, (y + 0.5) * height / Body - 0.5, to.AsSpan(at, 4));
                to[at + 3] = (byte)Math.Round(to[at + 3] * inside);
            }
        }
        return PngCodec.Encode(Bitmap.FromRgbaUnpremultiplied(to, new PixelSize(Canvas, Canvas)));

        // Bilinear, weighted by alpha so transparent pixels lend no color.
        void Sample(double x, double y, Span<byte> pixel)
        {
            var (left, top) = ((int)Math.Floor(x), (int)Math.Floor(y));
            double r = 0, g = 0, b = 0, a = 0;
            for (var dy = 0; dy < 2; dy++)
            {
                for (var dx = 0; dx < 2; dx++)
                {
                    var i = (Math.Clamp(top + dy, 0, height - 1) * width + Math.Clamp(left + dx, 0, width - 1)) * 4;
                    var weight = (dx == 0 ? 1 - (x - left) : x - left) * (dy == 0 ? 1 - (y - top) : y - top) * from[i + 3];
                    (r, g, b, a) = (r + from[i] * weight, g + from[i + 1] * weight, b + from[i + 2] * weight, a + weight);
                }
            }
            if (a <= 0) return;
            (pixel[0], pixel[1], pixel[2], pixel[3]) = ((byte)Math.Round(r / a), (byte)Math.Round(g / a), (byte)Math.Round(b / a), (byte)Math.Round(a));
        }
    }

    // How much of the pixel around the point lies in the rounded square (one pixel of anti-aliasing at the corners).
    private static double Coverage(double x, double y)
    {
        var dx = Math.Max(Math.Max(Radius - x, x - (Body - Radius)), 0);
        var dy = Math.Max(Math.Max(Radius - y, y - (Body - Radius)), 0);
        return Math.Clamp(Radius - Math.Sqrt(dx * dx + dy * dy) + 0.5, 0, 1);
    }
}
