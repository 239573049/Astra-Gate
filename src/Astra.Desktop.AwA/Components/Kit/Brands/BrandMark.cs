using System.Globalization;
using System.Text;
using AwAUI.Svg;

namespace Astra.Desktop.Components.Kit;

/// <summary>One gradient stop of a brand mark (<c>#AARRGGBB</c>, stop opacity already folded into alpha).</summary>
internal sealed record BrandStop(double Offset, string Color);

/// <summary>
/// A linear gradient of a brand mark or avatar tile. <paramref name="BoundingBox"/> coordinates are fractions of the shape's
/// bounds (SVG <c>objectBoundingBox</c>); otherwise they are in the mark's 24x24 user space.
/// </summary>
internal sealed record BrandGradient(bool BoundingBox, double X1, double Y1, double X2, double Y2, BrandStop[] Stops);

/// <summary>One filled path of a brand mark. A null <paramref name="Fill"/> with no gradient means "the current color".</summary>
internal readonly record struct BrandLayer(string Path, string? Fill, int Gradient, bool EvenOdd, double Opacity);

/// <summary>The tile lobehub draws behind a brand's mark in its Avatar component.</summary>
internal sealed record BrandAvatarSpec(string Background, string Foreground, double Multiple, string Variant, BrandGradient? BackgroundGradient);

/// <summary>A flattened brand mark: filled paths in a 24x24 view box (the form every @lobehub/icons mark takes), written as SVG once and kept.</summary>
internal sealed class BrandMark(BrandLayer[] layers, BrandGradient[] gradients)
{
    /// <summary>The drawing; current-color layers take the text color.</summary>
    public SvgDocument Document => field ??= SvgDocument.Parse(Markup());

    /// <summary>A CSS color of <c>#RRGGBB</c>, <c>#AARRGGBB</c> or a name.</summary>
    public static string Css(string color) => color is ['#', _, _, _, _, _, _, _, _] ? $"#{color[3..]}{color[1..3]}" : color;

    /// <summary>The gradient as the CSS background of a square tile.</summary>
    public static string CssGradient(BrandGradient g)
    {
        // CSS angles run clockwise from "up"; for a square tile the corner-to-corner and edge-to-edge lines brands use match SVG's own.
        var angle = Math.Atan2(g.X2 - g.X1, g.Y1 - g.Y2) * 180 / Math.PI;
        return $"linear-gradient({N(angle)}deg, {string.Join(", ", g.Stops.Select(s => $"{Css(s.Color)} {N(s.Offset * 100)}%"))})";
    }

    private string Markup()
    {
        var svg = new StringBuilder("<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 24 24\" fill=\"currentColor\">");
        if (gradients.Length > 0)
        {
            svg.Append("<defs>");
            for (var i = 0; i < gradients.Length; i++)
            {
                var g = gradients[i];
                svg.Append(CultureInfo.InvariantCulture, $"<linearGradient id=\"g{i}\" gradientUnits=\"{(g.BoundingBox ? "objectBoundingBox" : "userSpaceOnUse")}\" x1=\"{N(g.X1)}\" y1=\"{N(g.Y1)}\" x2=\"{N(g.X2)}\" y2=\"{N(g.Y2)}\">");
                foreach (var stop in g.Stops)
                {
                    var (color, opacity) = Split(stop.Color);
                    svg.Append(CultureInfo.InvariantCulture, $"<stop offset=\"{N(stop.Offset)}\" stop-color=\"{color}\" stop-opacity=\"{N(opacity)}\"/>");
                }
                svg.Append("</linearGradient>");
            }
            svg.Append("</defs>");
        }
        foreach (var layer in layers)
        {
            var (color, opacity) = layer.Gradient >= 0 ? ($"url(#g{layer.Gradient})", 1) : layer.Fill is { } fill ? Split(fill) : ("currentColor", 1);
            svg.Append(CultureInfo.InvariantCulture, $"<path d=\"{layer.Path}\" fill=\"{color}\" fill-rule=\"{(layer.EvenOdd ? "evenodd" : "nonzero")}\" fill-opacity=\"{N(opacity * layer.Opacity)}\"/>");
        }
        return svg.Append("</svg>").ToString();
    }

    private static (string Color, double Opacity) Split(string color)
        => color is ['#', _, _, _, _, _, _, _, _] ? ("#" + color[3..], int.Parse(color.AsSpan(1, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture) / 255.0) : (color, 1);

    private static string N(double value) => value.ToString("0.####", CultureInfo.InvariantCulture);
}
