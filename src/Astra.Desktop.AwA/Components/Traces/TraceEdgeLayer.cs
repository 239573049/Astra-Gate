using Astra.Desktop.Core.Traces;
using Astra.Desktop.Theme;
using AwAUI;
using AwAUI.Graphics;
using AwAUI.Text;
using Viewport = Astra.Desktop.Core.Traces.Viewport;

namespace Astra.Desktop.Components.Traces;

/// <summary>
/// The painted lines of a <see cref="TraceCanvas"/> and what rides them: bezier / step paths with React Flow's closed arrow marker, dashed failed / inferred legs, the
/// moving dash of an animated (in-flight) edge, and per in-flight request a dot or a labelled capsule going out or coming back, or a burst where it ended
/// (live.tsx <c>LiveDot</c>). It remembers where it drew the dots and the clickable steps, for the pointer.
/// </summary>
internal sealed class TraceEdgeLayer
{
    /// <summary>A dot as drawn: where, how far around it counts, the request and its hover text.</summary>
    public readonly record struct Dot(Point At, double Radius, string Id, string Title);

    private static readonly string[] Fonts = [.. ThemeTokens.FontStack.Split(',').Select(f => f.Trim().Trim('"'))];

    private readonly List<Dot> _dots = [];
    private readonly List<(List<Point> Line, string Select)> _clickable = [];
    private readonly Dictionary<string, double> _bursts = new(StringComparer.Ordinal);
    private readonly Dictionary<string, double> _fails = new(StringComparer.Ordinal);
    private readonly Dictionary<(string Text, float Size), TextLayout> _texts = [];

    /// <summary>The dot under a point of the canvas.</summary>
    public Dot? DotAt(Point p)
    {
        foreach (var d in _dots)
            if (Square(d.At.X - p.X) + Square(d.At.Y - p.Y) <= Square(d.Radius + 3)) return d;
        return null;
    }

    /// <summary>What the step under a point of the canvas selects.</summary>
    public string? EdgeAt(Point p)
    {
        foreach (var (line, select) in _clickable)
            for (var i = 1; i < line.Count; i++)
                if (Distance(p, line[i - 1], line[i]) <= 8) return select;
        return null;
    }

    /// <summary>Every dot of the last frame.</summary>
    internal IReadOnlyList<Dot> Dots => _dots;

    private static double Square(double x) => x * x;

    private static double Distance(Point p, Point a, Point b)
    {
        var (dx, dy) = ((double)b.X - a.X, (double)b.Y - a.Y);
        var length = dx * dx + dy * dy;
        var t = length <= 0 ? 0 : Math.Clamp(((p.X - a.X) * dx + (p.Y - a.Y) * dy) / length, 0, 1);
        return Math.Sqrt(Square(p.X - a.X - dx * t) + Square(p.Y - a.Y - dy * t));
    }

    /// <summary>Draws the graph's edges; <paramref name="time"/> is the animation clock in seconds, null while nothing moves (a still picture).</summary>
    public void Draw(DrawingSurfacePaintContext context, TraceGraph graph, IReadOnlyDictionary<string, EdgeShape> shapes, Viewport view, TraceLiveContext? live, double? time)
    {
        _dots.Clear();
        _clickable.Clear();
        var p = TracePalette.Peek();
        var g = context.DrawingContext;
        var seconds = time ?? 0;
        var z = view.Zoom;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        g.Save();
        g.Translate(context.ContentBox.X, context.ContentBox.Y);
        foreach (var edge in graph.Edges)
        {
            if (!shapes.TryGetValue(edge.Id, out var shape)) continue;
            var color = p.Edge(edge.Tone);
            float[]? dash = null;
            var offset = 0d;
            if (edge.Flow is { Retry: true })
            {
                // a retry heading down this line: orange, dashed 7 6, moving (flow.css .trace-edge-retry, 0.6 s per 13 px)
                color = p.Orange;
                dash = [(float)(7 * z), (float)(6 * z)];
                offset = 13 * (seconds / 0.6 % 1) * z;
            }
            else if (edge.Flow is { Failed.Count: > 0 })
            {
                // an attempt was just refused on this line: red, dotted 3 5 (.trace-edge-failed)
                color = p.Red;
                dash = [(float)(3 * z), (float)(5 * z)];
            }
            else if (edge.Animated)
            {
                dash = [(float)(5 * z), (float)(5 * z)];
                offset = 10 * (1 - seconds / 0.5 % 1) * z;
            }
            else if (edge.Dashed) dash = [(float)(5 * z), (float)(4 * z)];
            if (edge.Opacity is { } opacity) color = TracePalette.WithAlpha(color, opacity);
            g.StrokePath(PathOf(shape, view), color, new Stroke((float)(edge.StrokeWidth * z), StrokeCap.Butt, StrokeJoin.Round, dashes: dash, dashOffset: (float)offset));
            if (edge.Arrow) DrawArrow(g, shape, color, edge.StrokeWidth, view);
            if (edge.Step?.SelectId is { } select) _clickable.Add(([.. shape.Flatten().Select(pt => ToPoint(view.ToScreen(pt)))], select));
            if (edge.Flow is { } flow && live is not null) DrawFlow(context, edge, flow, shape, live, p, view, time, seen);
        }
        g.Restore();
        foreach (var gone in _bursts.Keys.Where(k => !seen.Contains(k)).ToList()) _bursts.Remove(gone);
        foreach (var gone in _fails.Keys.Where(k => !seen.Contains(k)).ToList()) _fails.Remove(gone);
    }

    private void DrawFlow(DrawingSurfacePaintContext context, TraceEdge edge, FlowData flow, EdgeShape shape, TraceLiveContext live, TracePalette p, Viewport view, double? time, HashSet<string> seen)
    {
        var g = context.DrawingContext;
        var now = live.NowMs();
        var t = TraceTexts.FromLoc;
        var seconds = time ?? 0;
        var z = view.Zoom;
        foreach (var id in flow.Requests)
        {
            if (live.Get(id) is not { } r) continue;
            var (mode, slow, duration) = TopologyPageLogic.Dot(r, flow.Role, now);
            if (mode == TopologyPageLogic.DotMode.Hidden) continue;
            var title = TopologyPageLogic.DotTitle(r, t, now);
            if (mode == TopologyPageLogic.DotMode.Burst)
            {
                // a burst at the agent (or at the provider when the upstream turned it down): r 5, scale 1 → 3.2, fading out over 0.9 s
                var key = edge.Id + "|" + id;
                seen.Add(key);
                if (!_bursts.TryGetValue(key, out var start)) _bursts[key] = start = seconds;
                var k = time is null ? 0 : Math.Clamp((seconds - start) / 0.9, 0, 1);
                if (k >= 1) continue;
                var end = ToPoint(view.ToScreen(flow.Role == "client" ? shape.Start : shape.End));
                var radius = 5 * (1 + 2.2 * k) * z;
                g.FillCircle(end, (float)radius, TracePalette.WithAlpha(TraceAnalysis.LivePhaseOf(r) == LivePhase.Failed ? p.Red : p.Green, 0.95 * (1 - k)));
                _dots.Add(new Dot(end, radius, id, title));
                continue;
            }
            var back = mode == TopologyPageLogic.DotMode.Back;
            Point At(double lag)
            {
                var way = ((seconds - lag + TopologyPageLogic.DotOffset(id) * duration) / duration % 1 + 1) % 1;
                return ToPoint(view.ToScreen(shape.PointAt(back ? 1 - way : way)));
            }
            var at = At(0);
            if (back)
            {
                // the answer streams back: a capsule naming what the model produces (thinking, text, a tool), two dots trailing it
                var (label, tone) = TopologyPageLogic.StageCapsule(r.Stage, t);
                var color = tone switch { "think" => p.Accent2, "write" => p.Accent, _ => p.Green };
                Ball(g, At(0.32), 3 * z, color, p, z);
                Ball(g, At(0.16), 3 * z, color, p, z);
                if (label is not null) _dots.Add(Capsule(context, at, label, color, Color.White, p.SurfaceSolid, z, id, title));
                else
                {
                    Ball(g, at, 4.5 * z, color, p, z);
                    _dots.Add(new Dot(at, 4.5 * z, id, title));
                }
                continue;
            }
            // going out: a capsule saying what the request carries (the user's prompt, tool results, a retry)
            var (text, outTone) = TopologyPageLogic.OutCapsule(r, slow, t);
            if (text is null)
            {
                Ball(g, at, 4.5 * z, slow ? p.Orange : p.Accent, p, z);
                _dots.Add(new Dot(at, 4.5 * z, id, title));
                continue;
            }
            var (fill, ink, rim) = outTone switch
            {
                "retry" or "slow" => (p.Orange, Color.White, p.SurfaceSolid),
                "result" => (p.SurfaceSolid, p.Green, p.Green),
                _ => (TracePalette.Cyan, TracePalette.Ink, p.SurfaceSolid),
            };
            _dots.Add(Capsule(context, at, text, fill, ink, rim, z, id, title));
        }
        // an attempt refused on this line: its status runs back from the account to the hub once (0.9 s), then fades there (0.6 s)
        foreach (var id in flow.Failed)
        {
            if (live.Get(id) is not { } r) continue;
            var key = edge.Id + "|fail|" + id;
            seen.Add(key);
            if (!_fails.TryGetValue(key, out var start)) _fails[key] = start = seconds;
            var elapsed = time is null ? 0.9 : seconds - start;
            var k = Math.Clamp(elapsed / 0.9, 0, 1);
            if (k < 1) g.FillCircle(ToPoint(view.ToScreen(shape.End)), (float)(5 * (1 + 2.2 * k) * z), TracePalette.WithAlpha(p.Red, 0.95 * (1 - k)));
            var alpha = elapsed <= 0.9 ? 1 : Math.Clamp(1 - (elapsed - 0.9) / 0.6, 0, 1);
            if (alpha <= 0) continue;
            if (alpha < 1) g.PushLayer(new LayerOptions((float)alpha));
            _dots.Add(Capsule(context, ToPoint(view.ToScreen(shape.PointAt(1 - k))), TopologyPageLogic.FailedLabel(r, t), p.Red, Color.White, p.SurfaceSolid, z, id, TopologyPageLogic.DotTitle(r, t, now)));
            if (alpha < 1) g.PopLayer();
        }
    }

    private static void Ball(DrawingContext g, Point at, double radius, Color color, TracePalette p, double zoom)
    {
        g.FillCircle(at, (float)(radius + 0.75 * zoom), p.SurfaceSolid);
        g.FillCircle(at, (float)(radius - 0.75 * zoom), color);
    }

    // A label riding a line (live.tsx Capsule): 17 px high, rounded, 10.5 px semibold text, centred on the moving point.
    private Dot Capsule(DrawingSurfacePaintContext context, Point at, string text, Color fill, Color ink, Color rim, double zoom, string id, string title)
    {
        var layout = Layout(context.TextEngine, text, (float)(10.5 * zoom));
        var w = layout.Width + 14 * zoom;
        var h = 17 * zoom;
        var box = new RoundRect(new Rect((float)(at.X - w / 2), (float)(at.Y - h / 2), (float)w, (float)h), (float)(h / 2));
        context.DrawingContext.FillRoundRect(box, fill);
        context.DrawingContext.StrokeRoundRect(box, rim, new Stroke((float)(1.5 * zoom)));
        layout.PaintDirect(context.DrawingContext, new Point(at.X - layout.Width / 2, at.Y - layout.Height / 2), new Paint(ink));
        return new Dot(at, Math.Max(w, h) / 2, id, title);
    }

    private TextLayout Layout(TextEngine engine, string text, float size)
    {
        if (_texts.TryGetValue((text, size), out var known)) return known;
        // A zoom under way asks for a new size in every frame.
        if (_texts.Count > 200) _texts.Clear();
        var style = new ParagraphStyle { TextStyle = new TextStyle { FontFamilies = Fonts, FontSize = size, FontWeight = 600 }, MaxLines = 1 };
        return _texts[(text, size)] = engine.CreateLayout(text, style, float.PositiveInfinity);
    }

    // React Flow's arrowclosed marker: 16 × 16 in stroke-width units over a 20-unit box, tip at the path's end.
    private static void DrawArrow(DrawingContext g, EdgeShape shape, Color color, double strokeWidth, Viewport view)
    {
        var unit = 16 * strokeWidth / 20 * view.Zoom;
        var way = shape.EndDirection();
        var tip = view.ToScreen(shape.End);
        var (bx, by) = (tip.X - way.X * 5 * unit, tip.Y - way.Y * 5 * unit);
        var head = new PathBuilder().MoveTo(ToPoint(tip))
            .LineTo(new Point((float)(bx - way.Y * 4 * unit), (float)(by + way.X * 4 * unit)))
            .LineTo(new Point((float)(bx + way.Y * 4 * unit), (float)(by - way.X * 4 * unit)))
            .Close().ToPath();
        g.FillPath(head, color);
        g.StrokePath(head, color, new Stroke((float)unit, StrokeCap.Round, StrokeJoin.Round));
    }

    private static VectorPath PathOf(EdgeShape shape, Viewport view)
    {
        var path = new PathBuilder().MoveTo(ToPoint(view.ToScreen(shape.Start)));
        foreach (var s in shape.Segments)
        {
            var end = ToPoint(view.ToScreen(s.P3));
            switch (s.Kind)
            {
                case SegmentKind.Line: path.LineTo(end); break;
                case SegmentKind.Quad: path.QuadTo(ToPoint(view.ToScreen(s.P1)), end); break;
                default: path.CubicTo(ToPoint(view.ToScreen(s.P1)), ToPoint(view.ToScreen(s.P2)), end); break;
            }
        }
        return path.ToPath();
    }

    private static Point ToPoint(Pt p) => new((float)p.X, (float)p.Y);
}
