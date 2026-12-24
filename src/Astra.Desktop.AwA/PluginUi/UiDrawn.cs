using System.Globalization;
using System.Numerics;
using System.Text.Json;
using System.Text.Json.Nodes;
using Astra.Desktop.Core.Plugins.V2;
using Astra.Desktop.Theme;
using AwAUI.Graphics;
using AwAUI.Text;
using Color = AwAUI.Color;
using Rect = AwAUI.Rect;
using RoundRect = AwAUI.RoundRect;
using static Astra.Desktop.PluginUi.UiJson;
using Point = AwAUI.Point;

namespace Astra.Desktop.PluginUi;

/// <summary>The colors of the drawn components, in the view's appearance.</summary>
internal sealed class UiColors(bool dark)
{
    public Color Text { get; } = Token("--arc-foreground", dark);

    public Color Secondary { get; } = Token("--arc-text-secondary", dark);

    public Color Muted { get; } = Token("--arc-text-muted", dark);

    public Color Line { get; } = Token("--arc-border-strong", dark);

    public Color Surface { get; } = Token("--arc-surface-raised", dark);

    public Color Accent { get; } = ArcThemeManager.PeekTokens().Accent;

    private static Color Token(string name, bool dark) => Color.Parse(ThemeTokens.Value(name, dark));

    /// <summary>One of the eight data colors.</summary>
    public static Color Palette(int index) => Color.Parse(PluginUiProtocol.Palette[((index % 8) + 8) % 8]);

    /// <summary>A tone token.</summary>
    public Color Tone(string? tone) => tone switch
    {
        "accent" => Accent,
        "success" => Token("--arc-success", dark),
        "warning" => Token("--arc-warning", dark),
        "danger" => Token("--arc-danger", dark),
        _ => Secondary,
    };

    /// <summary>A chart series: its data color (0–7), "#rrggbb", tone, else the next data color.</summary>
    public Color Series(JsonObject series, int index)
    {
        if (series["color"] is JsonValue number && number.TryGetValue<double>(out var n) && double.IsFinite(n)) return Palette((int)(n % 8));
        if (Hex(series.S("color")) is { } hex) return hex;
        return series.S("tone") is { } tone ? Tone(tone) : Palette(index);
    }

    /// <summary>A Canvas color: "#rrggbb", surface / text / muted / border, a data color's digit, or a tone.</summary>
    public Color? Paint(string? color) => color switch
    {
        null => null,
        "surface" => Surface,
        "text" => Text,
        "muted" => Muted,
        "border" => Line,
        [>= '0' and <= '9' and var digit] => Palette(digit - '0'),
        _ => Hex(color) ?? Tone(color),
    };

    private static Color? Hex(string? text) => text is ['#', ..] && text.Length == 7 && Color.TryParse(text, out var color) ? color : null;
}

/// <summary>What the drawn components share: text, arcs, and the small ones (sparkline, gauge, ring, QR code).</summary>
internal static class UiDrawn
{
    private static readonly string[] Fonts = ["Inter", "-apple-system", "Segoe UI", "PingFang SC", "Microsoft YaHei", "Noto Sans CJK SC", "sans-serif"];

    public static TextLayout Layout(TextEngine engine, string text, float size, Color color, int lines = 1) => engine.CreateLayout(text, new ParagraphStyle
    {
        TextStyle = new TextStyle { FontFamilies = Fonts, FontSize = size, Color = color }, MaxLines = lines, WhiteSpace = lines == 1 ? WhiteSpace.NoWrap : WhiteSpace.Pre,
    });

    public static Point At(double x, double y) => new((float)x, (float)y);

    public static Rect Box(double x, double y, double width, double height) => new((float)x, (float)y, (float)Math.Max(0, width), (float)Math.Max(0, height));

    public static void Line(DrawingContext g, double x0, double y0, double x1, double y1, Color color, double width = 1, params float[] dashes)
        => g.DrawLine(At(x0, y0), At(x1, y1), color, new Stroke((float)width, dashes: dashes.Length > 0 ? dashes : null));

    /// <summary>An event's position in the element that listens.</summary>
    public static Point Local(PointerEvent e) => e.CurrentTarget?.GetBoundingClientRect() is { } box ? new Point(e.Position.X - box.X, e.Position.Y - box.Y) : e.Position;

    private static void Arc(DrawingContext g, Point center, double radius, double from, double sweep, Color color, double width, bool round)
    {
        if (radius <= 0) return;
        var path = new PathBuilder().AddArc(center, (float)radius, (float)radius, (float)from, (float)sweep).ToPath();
        g.StrokePath(path, color, new Stroke((float)width, round ? StrokeCap.Round : StrokeCap.Butt));
    }

    public static void Slice(DrawingContext g, Point center, double radius, double from, double sweep, Color color, double width) => Arc(g, center, radius, from, sweep, color, width, false);

    public static Node Sparkline(PluginViewHost host, List<double> data, string? tone, bool area)
    {
        var values = data.Where(double.IsFinite).ToList();
        return new DrawingSurface(c =>
        {
            if (values.Count == 0) return;
            var (w, h) = (c.ContentBox.Width, c.ContentBox.Height);
            var (low, high) = (values.Min(), values.Max());
            var points = values.Select((v, i) => At(c.ContentBox.X + (i / Math.Max(1.0, values.Count - 1) * w), c.ContentBox.Y + h - 2 - ((v - low) / (high - low == 0 ? 1 : high - low) * (h - 4)))).ToArray();
            var color = new UiColors(host.Dark).Tone(tone ?? "accent");
            if (area) c.DrawingContext.FillArea(points, c.ContentBox.Bottom, color.WithAlpha(0.15f));
            c.DrawingContext.DrawPolyline(points, color, new Stroke(1.5f, StrokeCap.Round, StrokeJoin.Round));
        }) { Class = "shrink-0", Width = 120, Height = 32, PaintVersion = host.Version };
    }

    public static Node Gauge(PluginViewHost host, double value, double max, string? label, string? tone) => new DrawingSurface(c =>
    {
        var g = c.DrawingContext;
        var colors = new UiColors(host.Dark);
        var ratio = double.IsNaN(value) ? 0 : Math.Clamp(value / max, 0, 1);
        var center = At(c.ContentBox.X + (c.ContentBox.Width / 2), c.ContentBox.Bottom - 20);
        var radius = Math.Min(c.ContentBox.Width / 2, c.ContentBox.Height - 20) - 8;
        Arc(g, center, radius, Math.PI, Math.PI, colors.Line, 8, true);
        if (ratio > 0) Arc(g, center, radius, Math.PI, Math.PI * ratio, colors.Tone(tone ?? "accent"), 8, true);
        var number = Layout(c.TextEngine, PluginUiProtocol.Format("number", JsonValue.Create(double.IsNaN(value) ? 0 : value), PluginViewHost.Locale), 15, colors.Text);
        number.Paint(g, At(center.X - (number.Width / 2), center.Y - number.Height - 2));
        if (label is null) return;
        var name = Layout(c.TextEngine, label, 10, colors.Muted);
        name.Paint(g, At(center.X - (name.Width / 2), center.Y + 4));
    }) { Class = "shrink-0", Width = 140, Height = 90, PaintVersion = host.Version, AriaLabel = $"{label} {value} / {max}" };

    /// <summary>Progress as a ring with its percentage in the middle.</summary>
    public static Node Ring(PluginViewHost host, double value, string? label, string? tone)
    {
        var share = double.IsNaN(value) ? 0 : Math.Clamp(value, 0, 1);
        var ring = new DrawingSurface(c =>
        {
            var colors = new UiColors(host.Dark);
            Arc(c.DrawingContext, c.ContentBox.Center, 20, 0, Math.PI * 2, colors.Line, 5, false);
            if (share > 0) Arc(c.DrawingContext, c.ContentBox.Center, 20, -Math.PI / 2, Math.PI * 2 * share, colors.Tone(tone ?? "accent"), 5, true);
            var text = Layout(c.TextEngine, PluginUiProtocol.Format("percent", JsonValue.Create(share), PluginViewHost.Locale), 10, colors.Text);
            text.Paint(c.DrawingContext, At(c.ContentBox.Center.X - (text.Width / 2), c.ContentBox.Center.Y - (text.Height / 2)));
        }) { Class = Ui.Join("shrink-0", double.IsNaN(value) ? "animate-pulse" : null), Width = 48, Height = 48, PaintVersion = host.Version, Role = Role.ProgressBar, AriaLabel = label };
        return Ui.Row(8, ring, label is null ? null : UiRender.Small(label, Ink.Secondary));
    }

    /// <summary>A QR code with its quiet zone, black on white in both appearances; the text when it is too long for one.</summary>
    public static Node Qr(string value, float size)
    {
        if (QrEncoder.Encode(value) is not { } matrix) return Ui.Text(value, 11, wrap: true);
        var n = matrix.GetLength(0);
        return new Div
        {
            Class = "shrink-0 overflow-hidden rounded-[4px] bg-white",
            Children =
            [
                new DrawingSurface(c =>
                {
                    var cell = c.ContentBox.Width / (n + 8);
                    for (var row = 0; row < n; row++)
                        for (var column = 0; column < n; column++)
                            if (matrix[row, column]) c.DrawingContext.FillRect(new Rect(c.ContentBox.X + ((column + 4) * cell), c.ContentBox.Y + ((row + 4) * cell), cell + 0.2f, cell + 0.2f), Color.Black);
                }) { Width = size, Height = size, Role = Role.Image, AriaLabel = "QR" },
            ],
        };
    }
}

/// <summary>
/// Chart (04 §7): line, area, bar, stacked bar and donut from the spec the web draws, with the same ticks (<see cref="PluginUiProtocol.NiceTicks"/>). Pointing
/// at it shows the values there, a press selects a datum, a drag selects a range when <c>zoom</c> is on, and the legend hides series.
/// </summary>
internal sealed partial class UiChart : UiNode
{
    private const double Left = 44, Top = 8, Bottom = 22;
    private static readonly float[] GridDash = [2, 3], MarkDash = [4, 3], SeriesDash = [5, 4];
    private readonly HashSet<string> _hidden = [];
    private int? _hover;
    private (int From, int To)? _drag;
    private int _paint;
    private Plot _plot = null!;

    // What one build draws, and what the pointer is measured against.
    private sealed record Plot(List<JsonObject> Rows, List<JsonObject> All, string Kind, string XKey, string? XType)
    {
        public bool Bars => Kind is "bar" or "stackedBar";

        public double Right => All.Any(s => s.S("axis") == "right") ? 44 : 12;

        public double X(int i, double width)
        {
            if (Bars) return Left + ((i + 0.5) / Math.Max(1, Rows.Count) * width);
            if (XType is not ("time" or "number")) return Left + (Rows.Count <= 1 ? width / 2 : (double)i / (Rows.Count - 1) * width);
            var (low, high) = Range.Value;
            return Left + (high == low ? width / 2 : (Position(Rows[i]) - low) / (high - low) * width);
        }

        private Lazy<(double, double)> Range => _range ??= new(() => (Rows.Min(Position), Rows.Max(Position)));

        private Lazy<(double, double)>? _range;

        private double Position(JsonObject row) => XType == "time"
            ? DateTimeOffset.TryParse(row[XKey]?.ToString(), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var at) ? at.ToUnixTimeMilliseconds() : Num(row[XKey]) is var ms && double.IsNaN(ms) ? 0 : ms
            : Num(row[XKey]) is var n && double.IsNaN(n) ? 0 : n;

        public int Nearest(double x, double width)
        {
            var best = 0;
            for (var i = 1; i < Rows.Count; i++)
                if (Math.Abs(X(i, width) - x) < Math.Abs(X(best, width) - x)) best = i;
            return best;
        }
    }

    protected override Node Draw()
    {
        var rows = R.Rows(P, "data");
        if (P.Maybe("window") is >= 1 and < 1_000_000 and var window) rows = [.. rows.TakeLast((int)window)];
        if (P.B("loading")) return Ui.Spinner();
        var series = Objects(P["series"]).Where(s => s.S("key") is not null).ToList();
        if (rows.Count == 0 || series.Count == 0) return R.Empty(P);
        var x = P["x"] as JsonObject ?? [];
        _plot = new Plot(rows, series, P.S("kind") ?? "line", x.S("key") ?? "x", x.S("type"));
        if (_hover >= rows.Count) _hover = null;
        if (_drag is { } drag && Math.Max(drag.From, drag.To) >= rows.Count) _drag = null;
        var donut = _plot.Kind == "donut";
        var chart = new DrawingSurface(donut ? PaintDonut : Paint)
        {
            Key = "chart", Class = Ui.Join("w-full", P.Has("onSelect") ? "cursor-pointer" : null), Height = (float)Math.Max(80, Size(P["height"], 240)), PaintVersion = ++_paint, Role = Role.Image, AriaLabel = P.S("a11yLabel"),
            OnPointerMove = e => Point(e),
            OnPointerLeave = _ =>
            {
                (_hover, _drag) = (null, null);
                Refresh();
            },
            OnPointerDown = e =>
            {
                if (!P.B("zoom") || donut) return;
                var at = Index(e);
                _drag = (at, at);
                e.CurrentTarget?.SetPointerCapture(e.PointerId);
            },
            OnPointerUp = Release,
        };
        if (P.S("legend") == "none" || series.Count < 2 || donut) return chart;
        var colors = new UiColors(Host.Dark);
        var legend = new Div
        {
            Key = "legend", Class = "flex min-w-0 flex-row flex-wrap items-center gap-x-3 gap-y-1",
            Children =
            [
                .. series.Select((s, i) =>
                {
                    var key = s.S("key")!;
                    var entry = Ui.Pressable(Ui.Row(6, new Div { Class = "size-2.5 shrink-0 rounded-[2px]", Style = $"background-color:{colors.Series(s, i)}" }, UiRender.Small(s.S("label") ?? key)), () =>
                    {
                        if (!_hidden.Remove(key)) _hidden.Add(key);
                        Refresh();
                    }, Ui.Join("rounded-[4px]", _hidden.Contains(key) ? "opacity-40" : null), s.S("label") ?? key);
                    entry.Key = i;
                    return entry;
                }),
            ],
        };
        return new Div { Class = "flex min-w-0 flex-col gap-2", Children = P.S("legend") == "top" ? [legend, chart] : [chart, legend] };
    }

    private int Index(PointerEvent e) => _plot.Nearest(UiDrawn.Local(e).X, (e.CurrentTarget?.GetBoundingClientRect().Width ?? 0) - Left - _plot.Right);

    private void Point(PointerEvent e)
    {
        if (_plot.Kind == "donut") return;
        var at = Index(e);
        if (_hover == at && _drag is null) return;
        _hover = at;
        if (_drag is { } drag) _drag = (drag.From, at);
        Refresh();
    }

    private void Release(PointerEvent e)
    {
        var (rows, key) = (_plot.Rows, _plot.XKey);
        if (_drag is { } drag && drag.From != drag.To)
            Fire("onRange", new JsonObject { ["from"] = rows[Math.Min(drag.From, drag.To)][key]?.DeepClone(), ["to"] = rows[Math.Max(drag.From, drag.To)][key]?.DeepClone() });
        else if (_plot.Kind != "donut" && Shown().FirstOrDefault()?.S("key") is { } series) Fire("onSelect", new JsonObject { ["datum"] = rows[Index(e)].DeepClone(), ["series"] = series });
        else if (_plot.Kind == "donut" && _slices.FindIndex(s => s(UiDrawn.Local(e))) is >= 0 and var slice) Fire("onSelect", new JsonObject { ["datum"] = rows[slice].DeepClone(), ["series"] = _plot.All[0].S("key") });
        if (_drag is null) return;
        _drag = null;
        Refresh();
    }

    private List<JsonObject> Shown() => [.. _plot.All.Where(s => !_hidden.Contains(s.S("key")!))];

    private void Paint(DrawingSurfacePaintContext c)
    {
        var (plot, g, colors) = (_plot, c.DrawingContext, new UiColors(Host.Dark));
        var series = Shown();
        var (rows, right) = (plot.Rows, plot.Right);
        double width = c.ContentBox.Width - Left - right, height = c.ContentBox.Height - Top - Bottom, end = c.ContentBox.Width - right;
        if (width <= 0 || height <= 0) return;
        var stacked = plot.Kind == "stackedBar" || (plot.Kind == "area" && P.B("stacked"));
        double Value(JsonObject row, int s) => row.N(series[s].S("key")!);
        double Sum(JsonObject row, int upTo) => Enumerable.Range(0, upTo + 1).Sum(s => double.IsNaN(Value(row, s)) ? 0 : Value(row, s));

        (double, double) Extent(bool rightAxis)
        {
            var values = rows.SelectMany(row => Enumerable.Range(0, series.Count).Where(s => series[s].S("axis") == "right" == rightAxis).Select(s => stacked ? Sum(row, s) : Value(row, s))).Where(double.IsFinite).ToList();
            return values.Count == 0 ? (0, 1) : (Math.Min(0, values.Min()), values.Max());
        }
        void Label(string text, double x, double y, Color color, double anchor = 0)
        {
            var layout = UiDrawn.Layout(c.TextEngine, text, 10, color);
            layout.Paint(g, UiDrawn.At(x - (layout.Width * anchor), y - (layout.Height / 2)));
        }

        var axis = P["y"] as JsonObject ?? [];
        var (low, high) = Extent(false);
        var ticks = PluginUiProtocol.NiceTicks(axis.Maybe("min") ?? low, axis.Maybe("max") ?? high, (int)Math.Clamp(axis.Maybe("ticks") ?? 4, 1, 20));
        var rightTicks = series.Any(s => s.S("axis") == "right") && Extent(true) is var (rl, rh) ? PluginUiProtocol.NiceTicks(rl, rh) : [];
        double On(List<double> scale, double v) => Top + height - ((v - scale[0]) / (scale[^1] - scale[0] == 0 ? 1 : scale[^1] - scale[0]) * height);
        double Y(double v) => On(ticks, v);
        var (yFormat, rightFormat) = (axis.S("format") ?? "compact", (P["yRight"] as JsonObject)?.S("format") ?? "compact");
        foreach (var tick in ticks)
        {
            UiDrawn.Line(g, Left, Y(tick), end, Y(tick), colors.Line, 1, tick == 0 ? [] : GridDash);
            Label(R.Format(yFormat, JsonValue.Create(tick)), Left - 6, Y(tick), colors.Muted, 1);
        }
        foreach (var tick in rightTicks) Label(R.Format(rightFormat, JsonValue.Create(tick)), end + 6, On(rightTicks, tick), colors.Muted);
        var xFormat = (P["x"] as JsonObject)?.S("format") ?? (plot.XType == "time" ? "date" : null);
        var labels = Math.Min(rows.Count, Math.Max(2, (int)(width / 90)));
        for (var k = 0; k < labels; k++)
        {
            var i = (int)Math.Round(k * (rows.Count - 1) / (double)Math.Max(1, labels - 1));
            // Centred on its datum, but inside the picture at the ends.
            var name = UiDrawn.Layout(c.TextEngine, R.Format(xFormat, rows[i][plot.XKey]), 10, colors.Muted);
            name.Paint(g, UiDrawn.At(Math.Max(0, Math.Min(plot.X(i, width) - (name.Width / 2), c.ContentBox.Width - name.Width)), c.ContentBox.Height - 8 - (name.Height / 2)));
        }

        g.Save();
        g.ClipRect(UiDrawn.Box(0, 0, c.ContentBox.Width, Top + height + 3));
        if (plot.Bars) Bars();
        else for (var s = 0; s < series.Count; s++) Curve(s);
        g.Restore();
        Marks();
        if (_hover is { } hover) Tip(hover);
        if (_drag is { } drag && drag.From != drag.To)
        {
            var (a, b) = (plot.X(drag.From, width), plot.X(drag.To, width));
            g.FillRect(UiDrawn.Box(Math.Min(a, b), Top, Math.Abs(b - a), height), colors.Accent.WithAlpha(0.12f));
        }

        void Bars()
        {
            var group = width / rows.Count * 0.7;
            for (var i = 0; i < rows.Count; i++)
            {
                double floor = 0;
                for (var s = 0; s < series.Count; s++)
                {
                    var v = Value(rows[i], s) is var raw && double.IsFinite(raw) ? raw : 0;
                    var (from, to) = stacked ? (floor, floor + v) : (0, v);
                    if (stacked) floor += v;
                    var bar = stacked ? group : group / series.Count;
                    var box = UiDrawn.Box(plot.X(i, width) - (group / 2) + (stacked ? 0 : s * bar), Y(Math.Max(from, to)), Math.Max(1, bar - 1), Math.Abs(Y(from) - Y(to)));
                    g.FillRoundRect(new RoundRect(box, Math.Min(2, Math.Min(box.Width, box.Height) / 2)), colors.Series(series[s], plot.All.IndexOf(series[s])));
                }
            }
        }

        void Curve(int s)
        {
            var color = colors.Series(series[s], plot.All.IndexOf(series[s]));
            var scale = series[s].S("axis") == "right" ? rightTicks : ticks;
            var (runs, run) = (new List<List<Point>>(), new List<Point>());
            for (var i = 0; i < rows.Count; i++)
            {
                var v = stacked ? Sum(rows[i], s) : Value(rows[i], s);
                if (!double.IsFinite(v))
                {
                    if (P.S("gaps") == "zero") v = 0;
                    else
                    {
                        if (P.S("gaps") != "connect" && run.Count > 0)
                        {
                            runs.Add(run);
                            run = [];
                        }
                        continue;
                    }
                }
                var at = UiDrawn.At(plot.X(i, width), On(scale, v));
                if (P.S("curve") == "step" && run.Count > 0) run.Add(new Point(at.X, run[^1].Y));
                run.Add(at);
            }
            if (run.Count > 0) runs.Add(run);
            var smooth = P.S("curve") == "smooth";
            var stroke = new Stroke(2, StrokeCap.Round, StrokeJoin.Round, dashes: series[s].B("dashed") ? SeriesDash : null);
            foreach (var points in runs.Select(r => r.ToArray()))
            {
                if (points.Length > 1)
                {
                    if (plot.Kind == "area") g.FillArea(points, (float)On(scale, Math.Max(0, scale[0])), color.WithAlpha(0.15f), smooth);
                    if (smooth) g.DrawSmoothCurve(points, color, stroke);
                    else g.DrawPolyline(points, color, stroke);
                }
                // A lone point between gaps would not be seen as a line.
                if (P.S("points") == "always" || (P.S("points") != "never" && rows.Count <= 24) || points.Length == 1)
                    foreach (var point in points) g.FillCircle(point, 2.5f, color);
            }
        }

        void Marks()
        {
            foreach (var mark in Objects(P["marks"]).Take(50))
            {
                var color = colors.Tone(mark.S("tone") ?? "warning");
                if (mark.Maybe("y") is { } y)
                {
                    UiDrawn.Line(g, Left, Y(y), end, Y(y), color, 1, MarkDash);
                    if (mark.S("label") is { } name) Label(name, end - 4, Y(y) - 7, color, 1);
                }
                else if (mark["x"] is { } x && rows.FindIndex(r => JsonNode.DeepEquals(r[plot.XKey], x)) is >= 0 and var i)
                {
                    UiDrawn.Line(g, plot.X(i, width), Top, plot.X(i, width), Top + height, color, 1, MarkDash);
                    if (mark.S("label") is { } name) Label(name, plot.X(i, width) + 4, Top + 8, color);
                }
            }
        }

        void Tip(int i)
        {
            UiDrawn.Line(g, plot.X(i, width), Top, plot.X(i, width), Top + height, colors.Line);
            var lines = new List<string> { R.Format(xFormat ?? (plot.XType == "time" ? "datetime" : null), rows[i][plot.XKey]) };
            lines.AddRange(series.Select(s => $"{s.S("label") ?? s.S("key")}: {R.Format(s.S("axis") == "right" ? rightFormat : yFormat, rows[i][s.S("key")!])}"));
            var text = UiDrawn.Layout(c.TextEngine, string.Join('\n', lines), 11, colors.Text, lines.Count);
            var box = new RoundRect(UiDrawn.Box(Math.Max(0, Math.Min(plot.X(i, width) + 8, c.ContentBox.Width - text.Width - 12)), Top, text.Width + 12, text.Height + 8), 6);
            g.FillRoundRect(box, colors.Surface);
            g.StrokeRoundRect(box, colors.Line, new Stroke(1));
            text.Paint(g, UiDrawn.At(box.Rect.X + 6, Top + 4));
        }
    }

    // Hit tests of the donut's slices, one per row.
    private readonly List<Func<Point, bool>> _slices = [];

    private void PaintDonut(DrawingSurfacePaintContext c)
    {
        var (rows, g, colors) = (_plot.Rows, c.DrawingContext, new UiColors(Host.Dark));
        var key = _plot.All[0].S("key")!;
        var total = rows.Sum(r => r.Maybe(key) is > 0 and var v ? v : 0);
        var radius = (Math.Min(c.ContentBox.Height, 200) / 2) - 8;
        var center = UiDrawn.At(radius + 8, c.ContentBox.Height / 2);
        var (angle, thick) = (-Math.PI / 2, radius * 0.35);
        _slices.Clear();
        for (var i = 0; i < rows.Count; i++)
        {
            var sweep = rows[i].Maybe(key) is > 0 and var v ? v / total * Math.PI * 2 : 0;
            if (sweep > 0) UiDrawn.Slice(g, center, radius - (thick / 2), angle, sweep, UiColors.Palette(i), thick);
            var from = angle;
            _slices.Add(p =>
            {
                var turn = Math.Atan2(p.Y - center.Y, p.X - center.X) - from;
                turn -= Math.Floor(turn / (Math.PI * 2)) * Math.PI * 2;
                return turn < sweep && (p - center).Length <= radius && (p - center).Length >= radius - thick;
            });
            angle += sweep;
        }
        var format = (P["y"] as JsonObject)?.S("format");
        var sum = UiDrawn.Layout(c.TextEngine, R.Format(format ?? "compact", JsonValue.Create(total)), 14, colors.Text);
        sum.Paint(g, UiDrawn.At(center.X - (sum.Width / 2), center.Y - (sum.Height / 2)));
        var name = (P["x"] as JsonObject)?.S("key") ?? "label";
        for (var i = 0; i < rows.Count && 10 + (i * 18) < c.ContentBox.Height; i++)
        {
            g.FillRoundRect(new RoundRect(UiDrawn.Box(center.X + radius + 24, 10 + (i * 18), 10, 10), 2), UiColors.Palette(i));
            var line = UiDrawn.Layout(c.TextEngine, $"{rows[i][name]}  {R.Format(format ?? "number", rows[i][key])}", 12, colors.Text);
            line.Paint(g, UiDrawn.At(center.X + radius + 40, 15 + (i * 18) - (line.Height / 2)));
        }
    }
}

/// <summary>Canvas (02 §11): a list of rects, circles, lines, paths, texts and groups in a viewBox; the topmost with a <c>hit</c> under the pointer fires it.</summary>
internal sealed partial class UiCanvas : UiNode
{
    private const int MaxDepth = 32;
    private readonly List<(Rect Box, JsonObject Hit)> _hits = [];

    protected override Node Draw()
    {
        var ops = P["draw"] as JsonArray ?? [];
        var view = (P["viewBox"] as JsonArray)?.Select(Num).ToArray();
        if (view is not { Length: 4 } || !(view[2] > 0 && view[3] > 0) || !view.All(double.IsFinite)) view = null;
        return new DrawingSurface(c =>
        {
            _hits.Clear();
            var scale = view is null ? 1 : Math.Min(c.ContentBox.Width / view[2], c.ContentBox.Height / view[3]);
            var move = view is null ? Vector2.Zero : new Vector2((float)((-view[0] * scale) + ((c.ContentBox.Width - (view[2] * scale)) / 2)), (float)((-view[1] * scale) + ((c.ContentBox.Height - (view[3] * scale)) / 2)));
            var matrix = Matrix3x2.CreateScale((float)scale) * Matrix3x2.CreateTranslation(move);
            c.DrawingContext.Save();
            c.DrawingContext.Transform(matrix);
            Ops(c, ops, matrix, new UiColors(Host.Dark), 0);
            c.DrawingContext.Restore();
        })
        {
            Class = "w-full", Height = (float)Size(P["height"], 240), PaintVersion = Version, Role = Role.Image, AriaLabel = P.S("a11yLabel"),
            OnClick = e =>
            {
                var at = UiDrawn.Local(e);
                var hit = _hits.LastOrDefault(h => h.Box.Contains(at)).Hit;
                if (hit is null) return;
                if (hit.S("action") is not null) R.Send(hit);
                else Fire("onPick", (JsonObject)hit.DeepClone());
            },
        };
    }

    private void Ops(DrawingSurfacePaintContext c, JsonArray list, Matrix3x2 matrix, UiColors colors, int depth)
    {
        var g = c.DrawingContext;
        foreach (var op in list.OfType<JsonObject>())
        {
            var (fill, line) = (colors.Paint(op.S("fill")), colors.Paint(op.S("stroke")));
            var stroke = new Stroke((float)Math.Clamp(op.Maybe("strokeWidth") ?? 1, 0, 1000));
            double[] Numbers(string key) => (op[key] as JsonArray)?.Select(v => Num(v) is var n && double.IsFinite(n) ? n : 0).ToArray() ?? [];
            Rect? box = null;
            if (op["group"] is JsonArray group)
            {
                if (depth < MaxDepth) Ops(c, group, matrix, colors, depth + 1);
            }
            else if (Numbers("rect") is [var x, var y, var w, var h])
            {
                box = UiDrawn.Box(x, y, w, h);
                if (fill is { } f) g.FillRect(box.Value, f);
                if (line is { } l) g.StrokeRect(box.Value, l, stroke);
            }
            else if (Numbers("circle") is [var cx, var cy, var r] && r >= 0)
            {
                box = UiDrawn.Box(cx - r, cy - r, r * 2, r * 2);
                if (fill is { } f) g.FillEllipse(box.Value, f);
                if (line is { } l) g.StrokePath(VectorPath.FromEllipse(box.Value), l, stroke);
            }
            else if (Numbers("line") is [var x0, var y0, var x1, var y1]) g.DrawLine(UiDrawn.At(x0, y0), UiDrawn.At(x1, y1), line ?? colors.Line, stroke);
            else if (op.S("path") is { } data)
            {
                if (SvgPath.Parse(data) is not { } path) continue;
                box = path.Bounds;
                if (fill is { } f) g.FillPath(path, f);
                if (line is { } l) g.StrokePath(path, l, stroke);
            }
            else if (op["text"] is { } text)
            {
                var at = Numbers("at");
                var layout = UiDrawn.Layout(c.TextEngine, text.ToString(), op.S("size") switch { "lg" => 16, "sm" => 10, _ => 12 }, fill ?? colors.Text);
                box = UiDrawn.Box((at.Length > 0 ? at[0] : 0) - (layout.Width * op.S("anchor") switch { "middle" => 0.5, "end" => 1, _ => 0 }), (at.Length > 1 ? at[1] : 0) - (layout.Height / 2), layout.Width, layout.Height);
                layout.Paint(g, box.Value.TopLeft);
            }
            if (box is { } area && op["hit"] is JsonObject hit) _hits.Add((area.TransformBounds(matrix), hit));
        }
    }
}
