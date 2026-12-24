using System.Globalization;
using System.Text;
using Astra.Desktop.Core.Api;
using AwAUI.Graphics;
using Color = AwAUI.Color;
using Point = AwAUI.Point;
using Size = AwAUI.Size;
using CoreSvg = Astra.Desktop.Core.Plugins.V2.SvgDocument;
using SvgDocument = AwAUI.Svg.SvgDocument;

namespace Astra.Desktop.PluginUi;

/// <summary>
/// A picture of a plugin: a data URI, an https address, or a file of its own package. An SVG is reduced to the safe subset first
/// (<see cref="CoreSvg"/>: shapes only, no references, scripts or text) and drawn from those shapes. One that cannot be read shows nothing.
/// </summary>
internal sealed partial class UiImage : View
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(20);
    private ImageSource? _image;
    private Size? _natural;
    private (string? Source, bool Dark) _loaded;

    /// <summary>The view it is in.</summary>
    public PluginViewHost Host { get; set; } = null!;

    /// <summary>Its address.</summary>
    public string? Source { get; set; }

    /// <summary>What it shows, in words.</summary>
    public string? Alt { get; set; }

    /// <summary>contain, cover or fill.</summary>
    public string? Fit { get; set; }

    /// <summary>Corner token: none, md, lg.</summary>
    public string? Radius { get; set; }

    /// <summary>Width over height of its frame, which then takes the width it gets.</summary>
    public double? Ratio { get; set; }

    /// <summary>A square of this size (icons, avatars).</summary>
    public double? Box { get; set; }

    /// <inheritdoc />
    protected override void Attached() => Load();

    private async void Load()
    {
        var wanted = _loaded = (Source, Host.Dark);
        ImageSource? image = null;
        Size? natural = null;
        try
        {
            if (Source is { Length: > 0 } source) (image, natural) = await ReadAsync(source, wanted.Dark);
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or FormatException or ArgumentException or InvalidOperationException or IOException or ApiException)
        {
            // Nothing is shown, as for a broken picture on the web.
        }
        if (!IsMounted || _loaded != wanted) return;
        (_image, _natural) = (image, natural);
        Refresh();
    }

    /// <inheritdoc />
    protected override Node Render()
    {
        if (IsMounted && _loaded != (Source, Host.Dark)) Load();
        var corner = Radius switch { "lg" => "rounded-panel", "md" => "rounded-control", _ => null };
        var fit = Fit switch { "cover" => "object-cover", "fill" => "object-fill", _ => "object-contain" };
        if (Box is { } box) return new AwAUI.UI.Image { Source = _image, Alt = Alt, Class = Ui.Join("shrink-0", fit), Style = $"width:{KitStyle.Px(box)};height:{KitStyle.Px(box)}" };
        if (Ratio is > 0 and < 1000 and var ratio)
            return new Div
            {
                Class = Ui.Join("max-h-[480px] w-full overflow-hidden", corner), Style = string.Create(CultureInfo.InvariantCulture, $"aspect-ratio:{ratio:0.####}"),
                Children = [new AwAUI.UI.Image { Source = _image, Alt = Alt, Class = Ui.Join("size-full", fit) }],
            };
        // Like an <img>: never drawn larger than it is, only scaled down to fit.
        var size = _natural is { Width: > 0, Height: > 0 } n ? $"width:{KitStyle.Px(Math.Min(n.Width, 480 * n.Width / n.Height))};aspect-ratio:{Number(n.Width)} / {Number(n.Height)}" : null;
        return new AwAUI.UI.Image { Source = _image, Alt = Alt, Class = Ui.Join("max-h-[480px] max-w-full", fit, corner), Style = size };
    }

    private static string Number(double value) => value.ToString("0.###", CultureInfo.InvariantCulture);

    private async Task<(ImageSource?, Size?)> ReadAsync(string source, bool dark)
    {
        if (Host.Api is not { } api) return default;
        var svg = CoreSvg.IsSvg(source);
        byte[]? bytes = null;
        if (source.StartsWith("data:image/", StringComparison.Ordinal))
        {
            if (!svg) bytes = Convert.FromBase64String(source[(source.IndexOf(',') + 1)..]);
        }
        else
        {
            // Pictures come from https addresses and the plugin's own package only; the server refuses paths outside it.
            var external = source.StartsWith("https://", StringComparison.Ordinal);
            var asset = $"/api/plugins/v2/{Uri.EscapeDataString(Host.Target.Plugin)}/assets/{(source.StartsWith("./", StringComparison.Ordinal) ? source[2..] : source.TrimStart('/'))}";
            if (svg && !external) bytes = Encoding.UTF8.GetBytes(await api.Client.GetTextAsync(asset));
            else
            {
                using var http = new HttpClient { Timeout = Timeout };
                using var response = await http.GetAsync(external ? source : api.Client.BaseUrl + asset);
                response.EnsureSuccessStatusCode();
                bytes = await response.Content.ReadAsByteArrayAsync();
                svg = svg || response.Content.Headers.ContentType?.MediaType == "image/svg+xml";
            }
        }
        if (!svg) return bytes is null ? default : (ImageSource.FromBytes(bytes), null);
        return CoreSvg.TextOf(source, bytes) is { } text && CoreSvg.TryParse(text) is { } safe && SvgDocument.TryParse(Redraw(safe, dark ? "#f2f2f2" : "#1a1a1a"), out var document, out _) && document is not null
            ? (ImageSource.FromSvg(document), new Size((float)safe.Width, (float)safe.Height))
            : default;
    }

    /// <summary>The shapes of a parsed picture as an SVG of our own; <paramref name="currentColor"/> replaces "currentColor".</summary>
    internal static string Redraw(CoreSvg svg, string currentColor)
    {
        var text = new StringBuilder();
        string N(double value) => (double.IsFinite(value) ? value : 0).ToString("0.######", CultureInfo.InvariantCulture);
        string Color(string? paint) => paint is null ? "none" : paint.Trim().Equals("currentColor", StringComparison.OrdinalIgnoreCase) ? currentColor : System.Security.SecurityElement.Escape(paint);
        text.Append($"<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"{N(svg.Width)}\" height=\"{N(svg.Height)}\" viewBox=\"{N(svg.X)} {N(svg.Y)} {N(svg.Width)} {N(svg.Height)}\">");
        foreach (var s in svg.Shapes)
        {
            text.Append($"<path d=\"{System.Security.SecurityElement.Escape(s.PathData)}\" transform=\"matrix({string.Join(' ', s.Transform.Select(N))})\" fill=\"{Color(s.Fill)}\" fill-opacity=\"{N(s.FillOpacity)}\" ");
            text.Append($"fill-rule=\"{(s.EvenOdd ? "evenodd" : "nonzero")}\" stroke=\"{Color(s.Stroke)}\" stroke-width=\"{N(s.StrokeWidth)}\" stroke-opacity=\"{N(s.StrokeOpacity)}\" opacity=\"{N(s.Opacity)}\" ");
            text.Append($"stroke-linecap=\"{(s.LineCap is "round" or "square" ? s.LineCap : "butt")}\" stroke-linejoin=\"{(s.LineJoin is "round" or "bevel" ? s.LineJoin : "miter")}\"/>");
        }
        return text.Append("</svg>").ToString();
    }
}

/// <summary>Reads SVG path data (the <c>d</c> of a path) into a path to paint, for the Canvas component.</summary>
internal static class SvgPath
{
    private const int MaxLength = 200_000;

    /// <summary>The path, or null when the text is not path data.</summary>
    public static VectorPath? Parse(string data)
    {
        if (data.Length > MaxLength) return null;
        var path = new PathBuilder();
        double x = 0, y = 0, startX = 0, startY = 0, controlX = 0, controlY = 0;
        var at = 0;
        char command = '\0', previous = '\0';

        void Space()
        {
            while (at < data.Length && (char.IsWhiteSpace(data[at]) || data[at] == ',')) at++;
        }
        bool More()
        {
            Space();
            return at < data.Length && (char.IsAsciiDigit(data[at]) || data[at] is '-' or '+' or '.');
        }
        double Number()
        {
            Space();
            var from = at;
            if (at < data.Length && data[at] is '-' or '+') at++;
            while (at < data.Length && char.IsAsciiDigit(data[at])) at++;
            if (at < data.Length && data[at] == '.') at++;
            while (at < data.Length && char.IsAsciiDigit(data[at])) at++;
            if (at + 1 < data.Length && data[at] is 'e' or 'E' && (char.IsAsciiDigit(data[at + 1]) || data[at + 1] is '-' or '+'))
            {
                at += 2;
                while (at < data.Length && char.IsAsciiDigit(data[at])) at++;
            }
            return double.Parse(data.AsSpan(from, at - from), NumberStyles.Float, CultureInfo.InvariantCulture);
        }
        bool Flag()
        {
            Space();
            if (at >= data.Length || data[at] is not ('0' or '1')) throw new FormatException();
            return data[at++] == '1';
        }
        Point P(double px, double py) => new((float)px, (float)py);

        try
        {
            while (true)
            {
                Space();
                if (at >= data.Length) break;
                if (char.IsAsciiLetter(data[at])) command = data[at++];
                else if (command == '\0' || char.ToUpperInvariant(command) == 'Z' || !More()) return null;
                var relative = char.IsAsciiLetterLower(command);
                var (ox, oy) = relative ? (x, y) : (0, 0);
                switch (char.ToUpperInvariant(command))
                {
                    case 'M':
                        (x, y) = (ox + Number(), oy + Number());
                        (startX, startY) = (x, y);
                        path.MoveTo(P(x, y));
                        // Further pairs after a move are lines.
                        command = relative ? 'l' : 'L';
                        previous = 'M';
                        continue;
                    case 'L':
                        (x, y) = (ox + Number(), oy + Number());
                        path.LineTo(P(x, y));
                        break;
                    case 'H':
                        x = ox + Number();
                        path.LineTo(P(x, y));
                        break;
                    case 'V':
                        y = oy + Number();
                        path.LineTo(P(x, y));
                        break;
                    case 'C':
                    case 'S':
                        double ax, ay;
                        if (char.ToUpperInvariant(command) == 'C') (ax, ay) = (ox + Number(), oy + Number());
                        else (ax, ay) = previous is 'C' or 'S' ? ((2 * x) - controlX, (2 * y) - controlY) : (x, y);
                        (controlX, controlY) = (ox + Number(), oy + Number());
                        (x, y) = (ox + Number(), oy + Number());
                        path.CubicTo(P(ax, ay), P(controlX, controlY), P(x, y));
                        break;
                    case 'Q':
                    case 'T':
                        if (char.ToUpperInvariant(command) == 'Q') (controlX, controlY) = (ox + Number(), oy + Number());
                        else (controlX, controlY) = previous is 'Q' or 'T' ? ((2 * x) - controlX, (2 * y) - controlY) : (x, y);
                        (x, y) = (ox + Number(), oy + Number());
                        path.QuadTo(P(controlX, controlY), P(x, y));
                        break;
                    case 'A':
                        var (rx, ry, turn) = (Math.Abs(Number()), Math.Abs(Number()), Number() * Math.PI / 180);
                        var (large, sweep) = (Flag(), Flag());
                        var (toX, toY) = (ox + Number(), oy + Number());
                        Arc(path, x, y, rx, ry, turn, large, sweep, toX, toY);
                        (x, y) = (toX, toY);
                        break;
                    case 'Z':
                        path.Close();
                        (x, y) = (startX, startY);
                        break;
                    default:
                        return null;
                }
                previous = char.ToUpperInvariant(command);
            }
        }
        catch (Exception e) when (e is FormatException or InvalidOperationException)
        {
            return null;
        }
        return path.ToPath();
    }

    // An elliptical arc as cubics of at most a quarter turn (SVG 1.1, appendix F.6).
    private static void Arc(PathBuilder path, double x0, double y0, double rx, double ry, double turn, bool large, bool sweep, double x1, double y1)
    {
        if (rx == 0 || ry == 0 || (x0 == x1 && y0 == y1))
        {
            path.LineTo((float)x1, (float)y1);
            return;
        }
        var (sin, cos) = Math.SinCos(turn);
        var (dx, dy) = ((x0 - x1) / 2, (y0 - y1) / 2);
        var (ux, uy) = ((cos * dx) + (sin * dy), (cos * dy) - (sin * dx));
        var grow = (ux * ux / (rx * rx)) + (uy * uy / (ry * ry));
        if (grow > 1) (rx, ry) = (rx * Math.Sqrt(grow), ry * Math.Sqrt(grow));
        var below = (rx * rx * uy * uy) + (ry * ry * ux * ux);
        var k = (large == sweep ? -1 : 1) * Math.Sqrt(Math.Max(0, ((rx * rx * ry * ry) - below) / below));
        var (px, py) = (k * rx * uy / ry, -k * ry * ux / rx);
        var (cx, cy) = ((cos * px) - (sin * py) + ((x0 + x1) / 2), (sin * px) + (cos * py) + ((y0 + y1) / 2));
        var from = Math.Atan2((uy - py) / ry, (ux - px) / rx);
        var span = Math.Atan2((-uy - py) / ry, (-ux - px) / rx) - from;
        if (sweep && span < 0) span += Math.PI * 2;
        else if (!sweep && span > 0) span -= Math.PI * 2;
        var steps = Math.Max(1, (int)Math.Ceiling(Math.Abs(span) / (Math.PI / 2) - 1e-9));
        var step = span / steps;
        var handle = 4.0 / 3 * Math.Tan(step / 4);
        Point On(double a, double b) => new((float)((cos * rx * a) - (sin * ry * b) + cx), (float)((sin * rx * a) + (cos * ry * b) + cy));
        for (var i = 0; i < steps; i++)
        {
            var (s0, c0) = Math.SinCos(from + (i * step));
            var (s1, c1) = Math.SinCos(from + ((i + 1) * step));
            path.CubicTo(On(c0 - (handle * s0), s0 + (handle * c0)), On(c1 + (handle * s1), s1 - (handle * c1)), On(c1, s1));
        }
    }
}
