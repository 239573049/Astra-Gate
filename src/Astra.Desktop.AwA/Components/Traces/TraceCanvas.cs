using Astra.Desktop.Core.I18n;
using Astra.Desktop.Core.Traces;
using Astra.Desktop.Platform;
using AwAUI;
using AwAUI.Platform;
using AwAUI.UI;
using Viewport = Astra.Desktop.Core.Traces.Viewport;
using Box = Astra.Desktop.Core.Traces.Box;

namespace Astra.Desktop.Components.Traces;

/// <summary>
/// The trace canvas (canvas.tsx <c>TraceCanvas</c> on React Flow): positioned card / hub / provider nodes with bezier, flow and step edges over a dotted background,
/// pan (drag the background, wheel / trackpad scroll), zoom (⌘ / Ctrl + wheel, pinch, the toolbar; 25 % – 250 %), node dragging (remembered under
/// <see cref="LayoutKey"/>), click to select, a fitted first view, a minimap, the toolbar (zoom out / % / zoom in, fit, reset layout, 详情 switch), the hint pill and the
/// inspector panel shown while the switch is on and a node is selected. In-flight requests ride the topology lines (<see cref="TraceEdgeLayer"/>).
/// <para>Only a new graph rebuilds nodes. Panning, zooming and dragging move the finished elements and repaint the drawn layers.</para>
/// </summary>
public sealed partial class TraceCanvas : View
{
    // the durations canvas.tsx passes (ms)
    private const double ZoomMs = 150;
    private const double FitMs = 200;
    private const double FocusMs = 300;

    private sealed record NodeParts(Ref<Element> Frame, Ref<Element> Box);

    private sealed record NodeDrag(TraceNode Node, Point Start, Pt Origin)
    {
        public bool Moved { get; set; }
    }

    private readonly Ref<Element> _stage = new();
    private readonly Ref<Element> _pane = new();
    private readonly Ref<Element> _world = new();
    private readonly Ref<Element> _dots = new();
    private readonly Ref<Element> _lines = new();
    private readonly Ref<Element> _map = new();
    private readonly Dictionary<string, NodeParts> _nodes = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Ref<Element>> _labels = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Size> _sizes = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Box> _boxes = new(StringComparer.Ordinal);
    private readonly Dictionary<string, EdgeShape> _shapes = new(StringComparer.Ordinal);
    private readonly HashSet<Element> _breathing = [];
    private readonly TraceEdgeLayer _edges = new();
    private readonly State<int> _percent = new(100);
    private readonly State<(string Text, double X, double Y)?> _hovered = new(((string Text, double X, double Y)?)null);
    private Dictionary<string, Pt>? _moved;
    private TraceGraph _graph = TraceGraph.Empty;
    private Viewport _view = Viewport.Identity;
    private Size _size;
    private bool _dirty;
    private bool _fitted;
    private bool _refit;
    private bool _started;
    private (string Id, int Seq)? _focused;
    private string? _focusId;
    private NodeDrag? _drag;
    private (Point From, Viewport View)? _pan;
    private (Point From, Viewport View)? _mapPan;
    private double _mapScale = 1;
    private IDisposable? _frames;
    private TimeSpan _framesFrom;
    private int _tween;

    /// <summary>The graph shown. One that arrives while a node is dragged waits for the drop.</summary>
    public TraceGraph Graph { get; set; } = TraceGraph.Empty;

    /// <summary>Remember dragged positions under this key (the topology); otherwise they last while the canvas is open.</summary>
    public string? LayoutKey { get; set; }

    /// <summary>The live feed (dots on flow lines, the live line of in-flight cards); null when the view has none.</summary>
    public TraceLiveContext? Live { get; set; }

    /// <summary>A client kind's display name (icon fallbacks).</summary>
    public Func<string?, string> ClientLabel { get; set; } = null!;

    /// <summary>The selected node (accent ring).</summary>
    public string? Selected { get; set; }

    /// <summary>The details of the selected node, shown while the 详情 switch is on.</summary>
    public InspectorModel? Inspector { get; set; }

    /// <summary>Follows an inspector's link.</summary>
    public Action<TraceRoute>? OpenRoute { get; set; }

    /// <summary>A node was clicked (or a step label naming one): the page decides what selecting means (a folded group opens instead).</summary>
    public Action<string?>? SelectRequested { get; set; }

    /// <summary>The canvas got this width.</summary>
    public Action<double>? WidthChanged { get; set; }

    /// <summary>A node to centre the view on at a readable zoom (the session's "next anomaly"), with a counter so that the same one moves again.</summary>
    public (string Id, int Seq)? Focus { get; set; }

    /// <summary>The current pan / zoom.</summary>
    internal Viewport CurrentView => _view;

    // ---- life

    /// <inheritdoc />
    protected override void Attached()
    {
        base.Attached();
        if (Root is not { } root) return;
        void Laid(UIRoot _) => Arrange();
        root.LayoutCompleted += Laid;
        TraceInspectorSwitch.Changed += Refresh;
        OnDetach(() =>
        {
            root.LayoutCompleted -= Laid;
            TraceInspectorSwitch.Changed -= Refresh;
            StopFrames();
            _tween++;
        });
        if (Live?.Store is not { } store) return;
        void Changed()
        {
            _lines.InvalidatePaint();
            SyncFrames();
        }
        store.ListChanged += Changed;
        OnDetach(() => store.ListChanged -= Changed);
    }

    /// <inheritdoc />
    protected override Node Render()
    {
        var p = TracePalette.Current;
        _moved ??= TraceLayouts.Read(LayoutKey);
        if (!_started)
        {
            // Only a jump asked for from now on moves the view: a canvas opened later starts fitted.
            _started = true;
            _focused = Focus;
        }
        if (Focus is { } focus && focus != _focused)
        {
            _focused = focus;
            _focusId = focus.Id;
        }
        if (_drag is null) _graph = Graph;
        Forget();
        _dirty = true;
        var world = new Div
        {
            Ref = _world,
            // The labels are scaled with the world; an empty box lets clicks between the nodes through to the pane.
            Class = "pointer-events-none absolute left-0 top-0 size-0 origin-top-left",
        };
        foreach (var edge in _graph.Edges)
            if (EdgeLabel(edge, p) is { } label) world.Children.Add(label);
        foreach (var node in _graph.Nodes) world.Children.Add(NodeFrame(node));
        var inspector = TraceInspectorSwitch.On && Selected is not null ? Inspector : null;
        return new Div
        {
            Class = "relative flex min-h-[420px] min-w-0 flex-1 flex-col overflow-hidden rounded-panel border bg-surface select-none",
            Style = $"border-color:{TracePalette.Css(p.Separator)}",
            Children =
            [
                new Div
                {
                    Ref = _stage,
                    Class = "relative min-h-0 flex-1 overflow-hidden",
                    OnWheel = Wheel,
                    OnPinch = e => SetView(_view.ZoomAround(ToPt(Local(e.Focus)), _view.Zoom * e.DeltaScale)),
                    Children =
                    [
                        Pane(),
                        world,
                        Glass(p, "left-[15px] top-[15px] rounded-full px-2.5 py-0.5 text-[11.5px] text-secondary", new Span { Children = [Loc.T("traces.canvas.hint")] }),
                        Toolbar(p),
                        Minimap(),
                        new DotTip { Tip = _hovered },
                    ],
                },
                inspector is null ? null : InspectorPanel(inspector, p),
            ],
        };
    }

    // What belongs to nodes and edges that are gone.
    private void Forget()
    {
        var nodes = _graph.Nodes.Select(n => n.Id).ToHashSet(StringComparer.Ordinal);
        foreach (var gone in _nodes.Keys.Where(k => !nodes.Contains(k)).ToList())
        {
            _nodes.Remove(gone);
            _sizes.Remove(gone);
        }
        foreach (var gone in _labels.Keys.Except(_graph.Edges.Select(e => e.Id)).ToList()) _labels.Remove(gone);
        if (LayoutKey is not null) return;
        foreach (var gone in _moved!.Keys.Where(k => !nodes.Contains(k)).ToList()) _moved.Remove(gone);
    }

    // ---- nodes and labels

    private Pt PositionOf(TraceNode node) => _moved!.TryGetValue(node.Id, out var at) ? at : new Pt(node.X, node.Y);

    private Div NodeFrame(TraceNode node)
    {
        if (!_nodes.TryGetValue(node.Id, out var parts)) _nodes[node.Id] = parts = new NodeParts(new Ref<Element>(), new Ref<Element>());
        var at = PositionOf(node);
        var frame = new Div
        {
            Key = "node:" + node.Id,
            Ref = parts.Frame,
            Class = "pointer-events-auto absolute w-max cursor-pointer",
            Style = $"left:{KitStyle.Px(at.X)};top:{KitStyle.Px(at.Y)}",
            OnPointerDown = e =>
            {
                if (e.Button != PointerButtons.Left) return;
                _drag = new NodeDrag(node, e.Position, PositionOf(node));
                e.CurrentTarget?.SetPointerCapture(e.PointerId);
                e.PreventDefault();
            },
            OnPointerMove = e => DragTo(node.Id, e.Position),
            OnPointerUp = _ => Drop(node.Id, cancelled: false),
            OnPointerCancel = _ => Drop(node.Id, cancelled: true),
            Children = [new TraceNodeView { Node = node, Selected = node.Id == Selected, Live = Live, ClientLabel = ClientLabel, Box = parts.Box }],
        };
        frame.Attributes["data-node"] = node.Id;
        return frame;
    }

    private void DragTo(string id, Point at)
    {
        if (_drag is not { } drag || drag.Node.Id != id) return;
        var dx = at.X - drag.Start.X;
        var dy = at.Y - drag.Start.Y;
        if (!drag.Moved && Math.Abs(dx) + Math.Abs(dy) < 2) return;
        drag.Moved = true;
        var to = new Pt(drag.Origin.X + dx / _view.Zoom, drag.Origin.Y + dy / _view.Zoom);
        _moved![id] = to;
        if (_nodes.GetValueOrDefault(id)?.Frame.Current is { } frame) frame.SetStyleOverrides([new("left", KitStyle.Px(to.X)), new("top", KitStyle.Px(to.Y))]);
        Reshape();
    }

    private void Drop(string id, bool cancelled)
    {
        if (_drag is not { } drag || drag.Node.Id != id) return;
        _drag = null;
        if (_nodes.GetValueOrDefault(id)?.Frame.Current is { } frame)
        {
            frame.SetStyleOverride("left", null);
            frame.SetStyleOverride("top", null);
        }
        if (drag.Moved) TraceLayouts.Write(LayoutKey, _moved!);
        else if (!cancelled) SelectRequested?.Invoke(id);
        // The dropped place becomes the node's own style, and a graph that came meanwhile shows.
        Refresh();
    }

    private Div? EdgeLabel(TraceEdge edge, TracePalette p)
    {
        Node? content = null;
        string? select = null;
        if (edge is { Type: EdgeType.Step, Step: { Label.Length: > 0 } step })
        {
            // .trace-step-label: tools on top, the gap under them; a long tool list is cut off, the time never is
            var tools = !string.IsNullOrEmpty(step.Tools);
            select = step.SelectId;
            content = Ui.Tip(step.Label, new Div
            {
                Class = Ui.Join("hairline flex max-w-[120px] min-w-0 flex-col items-center border-[0.5px] border-dashed text-[11px]", tools ? "rounded-[9px] px-[9px] py-0.5" : "rounded-full px-2",
                    select is null ? null : "cursor-pointer"),
                Style = $"background:{TracePalette.Css(p.SurfaceSolid)};border-color:{TracePalette.Css(TracePalette.WithAlpha(p.Label, 0.2))}",
                Children =
                [
                    tools ? new Div { Class = "w-full truncate text-center leading-[14px] text-foreground", Children = [step.Tools!] } : null,
                    string.IsNullOrEmpty(step.Gap) ? null
                        : new Div { Class = Ui.Join("whitespace-nowrap text-secondary", tools ? "leading-[14px]" : "leading-[18px]"), Children = [step.Gap] },
                ],
            });
        }
        else if (!string.IsNullOrEmpty(edge.Label))
            // .trace-edge-label: a pill on surface-solid
            content = new Div
            {
                Class = "hairline rounded-full border-[0.5px] px-[7px] text-[11.5px] leading-[18px] whitespace-nowrap text-secondary",
                Style = $"background:{TracePalette.Css(p.SurfaceSolid)};border-color:{TracePalette.Css(p.Separator)}",
                Children = [edge.Label],
            };
        if (content is null) return null;
        if (!_labels.TryGetValue(edge.Id, out var element)) _labels[edge.Id] = element = new Ref<Element>();
        var label = new Div
        {
            Key = "label:" + edge.Id,
            Ref = element,
            Class = Ui.Join("absolute w-max -translate-x-1/2 -translate-y-1/2", edge.Type == EdgeType.Step ? "pointer-events-auto" : null),
            Children = [content],
        };
        if (select is not null)
            label.OnPointerDown = e =>
            {
                if (e.Button == PointerButtons.Left) SelectRequested?.Invoke(select);
            };
        label.Attributes["data-edge"] = edge.Id;
        return label;
    }

    // ---- placing

    // After a layout: the cards have their sizes, so the edges can attach to them.
    private void Arrange()
    {
        if (_stage.Current is not { IsAttached: true } stage) return;
        var size = stage.BoundingRect.Size;
        if (size.Width <= 0 || size.Height <= 0) return;
        var changed = _dirty || size != _size;
        foreach (var node in _graph.Nodes)
        {
            if (_nodes.GetValueOrDefault(node.Id)?.Frame.Current is not { IsAttached: true } frame) continue;
            var measured = new Size((float)(node.Width ?? frame.BoundingRect.Width), (float)(node.Height ?? frame.BoundingRect.Height));
            if (_sizes.TryGetValue(node.Id, out var known) && Math.Abs(known.Width - measured.Width) < 1 && Math.Abs(known.Height - measured.Height) < 1) continue;
            _sizes[node.Id] = measured;
            changed = true;
        }
        if (!changed) return;
        _dirty = false;
        if (Math.Abs(size.Width - _size.Width) > 0.5) UiThread.Post(() => WidthChanged?.Invoke(size.Width));
        _size = size;
        Reshape();
        if (!_fitted && _boxes.Count > 0)
        {
            _fitted = true;
            ApplyView(Viewport.Fit(WorldBounds(), size.Width, size.Height));
        }
        if (_refit)
        {
            _refit = false;
            FitView();
        }
        if (_focusId is { } id && _boxes.TryGetValue(id, out var box))
        {
            // setCenter(…, { zoom: max(zoom, 0.9), duration: 300 })
            _focusId = null;
            AnimateTo(Viewport.Center(new Pt(box.X + box.Width / 2, box.Y + box.Height / 2), Math.Max(_view.Zoom, 0.9), size.Width, size.Height), FocusMs);
        }
        SyncFrames();
    }

    // The boxes of the nodes where they are now, the edges between them and the labels on those.
    private void Reshape()
    {
        _boxes.Clear();
        foreach (var node in _graph.Nodes)
        {
            if (!_sizes.TryGetValue(node.Id, out var size)) continue;
            var at = PositionOf(node);
            _boxes[node.Id] = new Box(at.X, at.Y, size.Width, size.Height);
        }
        _shapes.Clear();
        foreach (var edge in _graph.Edges)
        {
            if (ShapeOf(edge) is not { } shape) continue;
            _shapes[edge.Id] = shape;
            if (_labels.GetValueOrDefault(edge.Id)?.Current is { } label)
                label.SetStyleOverrides([new("left", KitStyle.Px(shape.Label.X)), new("top", KitStyle.Px(shape.Label.Y))]);
        }
        _lines.InvalidatePaint();
        _map.InvalidatePaint();
    }

    private EdgeShape? ShapeOf(TraceEdge edge)
    {
        if (!_boxes.TryGetValue(edge.Source, out var s) || !_boxes.TryGetValue(edge.Target, out var t)) return null;
        var a = EdgeGeometry.HandlePoint(s, edge.SourceHandle);
        var b = EdgeGeometry.HandlePoint(t, edge.TargetHandle);
        // a topology line into a provider card ends on the card's left border, level with its row (nodes.tsx .trace-row-handle)
        if (edge.TargetRow is { } row && _graph.Nodes.FirstOrDefault(n => n.Id == edge.Target)?.Rows is { } rows)
            for (var i = 0; i < rows.Count; i++)
                if (rows[i].Id == row) b = new Pt(t.X, t.Y + TraceNodeView.RowCenterY(i));
        return edge.Type == EdgeType.Step ? EdgeGeometry.Step(a, edge.SourceHandle, b, edge.TargetHandle, edge.Step?.Wrap)
            : EdgeGeometry.Bezier(a, edge.SourceHandle, b, edge.TargetHandle);
    }

    private Box WorldBounds()
    {
        Box? all = null;
        foreach (var box in _boxes.Values) all = all is { } a ? a.Union(box) : box;
        return all ?? new Box(0, 0, 0, 0);
    }

    // ---- pan and zoom

    /// <summary><c>fitView({ padding: 0.18, maxZoom: 1, duration: 200 })</c> (the toolbar's fit buttons).</summary>
    internal void FitView()
    {
        if (_boxes.Count > 0 && _size.Width > 0) AnimateTo(Viewport.Fit(WorldBounds(), _size.Width, _size.Height), FitMs);
    }

    private void ZoomBy(double factor) => AnimateTo(_view.ZoomAround(new Pt(_size.Width / 2, _size.Height / 2), _view.Zoom * factor), ZoomMs);

    /// <summary>Forgets dragged positions and fits the view again (canvas.tsx <c>resetLayout</c>: new positions, then an animated fit).</summary>
    internal void ResetLayout()
    {
        _moved!.Clear();
        TraceLayouts.Write(LayoutKey, _moved);
        _refit = true;
        Refresh();
    }

    // A view the user moved to (pan, wheel, minimap): ends any transition and applies at once.
    private void SetView(Viewport view)
    {
        _tween++;
        ApplyView(view);
    }

    // React Flow's duration (d3-zoom's smooth zoom), one step per frame; a jump when motion is off.
    private void AnimateTo(Viewport target, double ms)
    {
        if (Root?.Clock is not { } clock || !TraceUi.Animates(Root) || _size.Width <= 0 || target == _view)
        {
            SetView(target);
            return;
        }
        var run = ++_tween;
        var tween = new ViewportTween(_view, target, _size.Width, _size.Height);
        var from = clock.Now;
        void Step()
        {
            if (run != _tween) return;
            var f = (clock.Now - from).TotalMilliseconds / ms;
            ApplyView(tween.At(f));
            if (f < 1) clock.ScheduleFrame(Step);
        }
        clock.ScheduleFrame(Step);
    }

    private void ApplyView(Viewport view)
    {
        _view = view;
        _world.Current?.SetStyleOverride("transform", string.Create(System.Globalization.CultureInfo.InvariantCulture, $"translate({view.X:0.###}px,{view.Y:0.###}px) scale({view.Zoom:0.#####})"));
        _percent.Value = (int)Math.Round(view.Zoom * 100);
        _dots.InvalidatePaint();
        _lines.InvalidatePaint();
        _map.InvalidatePaint();
    }

    private void Wheel(WheelEvent e)
    {
        // trackpad / wheel pans; ⌘ or Ctrl + wheel zooms (canvas.tsx: panOnScroll, zoomActivationKeyCode Meta / Control)
        e.PreventDefault();
        if ((e.Modifiers & (KeyModifiers.Control | KeyModifiers.Meta)) != 0)
        {
            SetView(_view.ZoomAround(ToPt(Local(e.Position)), _view.Zoom * WheelZoom(e)));
            return;
        }
        // React Flow's panOnScrollSpeed 0.5
        SetView(_view.Pan(-e.DeltaX * 0.5, -e.DeltaY * 0.5));
    }

    // A notch (100 px) is a quarter of a doubling; a trackpad's small steps count double.
    private static double WheelZoom(WheelEvent e) => Math.Pow(2, -e.DeltaY / (e.IsPrecise ? 50 : 100) * 0.25);

    private Point Local(Point client)
    {
        if (_stage.Current?.GetBoundingClientRect() is not { } r) return client;
        return new Point(client.X - r.Left, client.Y - r.Top);
    }

    private static Pt ToPt(Point p) => new(p.X, p.Y);

    // ---- the drawn layers

    private Div Pane()
    {
        var pane = new Div
        {
            Ref = _pane,
            Class = "absolute inset-0 cursor-move",
            OnPointerDown = e =>
            {
                if (e.Button != PointerButtons.Left) return;
                var at = Local(e.Position);
                if (_edges.DotAt(at) is { } dot) Live?.OpenRequest(dot.Id);
                else if (_edges.EdgeAt(at) is { } select) SelectRequested?.Invoke(select);
                else
                {
                    _pan = (at, _view);
                    e.CurrentTarget?.SetPointerCapture(e.PointerId);
                }
                e.PreventDefault();
            },
            OnPointerMove = e =>
            {
                var at = Local(e.Position);
                if (_pan is { } pan)
                {
                    SetView(pan.View.Pan(at.X - pan.From.X, at.Y - pan.From.Y));
                    return;
                }
                var dot = _edges.DotAt(at);
                _hovered.Value = dot is { } d ? (d.Title, at.X, at.Y) : null;
                _pane.Current?.SetStyleOverride("cursor", dot is not null || _edges.EdgeAt(at) is not null ? "pointer" : null);
            },
            OnPointerUp = _ => _pan = null,
            OnPointerCancel = _ => _pan = null,
            OnPointerLeave = _ => _hovered.Value = null,
            Children =
            [
                new DrawingSurface(DrawDots) { Ref = _dots, Class = "pointer-events-none absolute inset-0 size-full" },
                new DrawingSurface(DrawEdges) { Ref = _lines, Class = "pointer-events-none absolute inset-0 size-full" },
            ],
        };
        pane.Attributes["data-slot"] = "trace-pane";
        return pane;
    }

    // React Flow Background variant="dots" gap=20 size=1, label at 16 %.
    private void DrawDots(DrawingSurfacePaintContext context)
    {
        var gap = 20 * _view.Zoom;
        if (gap < 3) return;
        var box = context.ContentBox;
        var points = new List<Point>();
        var (left, top) = ((_view.X % gap + gap) % gap - gap, (_view.Y % gap + gap) % gap - gap);
        for (var y = top; y <= box.Height + gap; y += gap)
            for (var x = left; x <= box.Width + gap; x += gap)
                points.Add(new Point((float)(box.X + x), (float)(box.Y + y)));
        context.DrawingContext.FillCircles(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(points), (float)(0.5 * _view.Zoom), TracePalette.WithAlpha(TracePalette.Peek().Label, 0.16));
    }

    private void DrawEdges(DrawingSurfacePaintContext context) => _edges.Draw(context, _graph, _shapes, _view, Live, _frames is null ? null : (Root!.Clock!.Now - _framesFrom).TotalSeconds);

    private Div Minimap()
    {
        var map = new Div
        {
            Class = "absolute bottom-[15px] right-[15px] h-[150px] w-[200px] cursor-move",
            Role = Role.Image,
            AriaLabel = Loc.T("traces.canvas.minimap"),
            OnPointerDown = e =>
            {
                if (e.Button != PointerButtons.Left) return;
                _mapPan = (e.Position, _view);
                e.CurrentTarget?.SetPointerCapture(e.PointerId);
                e.PreventDefault();
            },
            OnPointerMove = e =>
            {
                if (_mapPan is not { } from) return;
                // dragging the view rectangle moves the view the same way over the world
                var k = _mapScale * from.View.Zoom;
                SetView(from.View.Pan(-(e.Position.X - from.From.X) * k, -(e.Position.Y - from.From.Y) * k));
            },
            OnPointerUp = _ => _mapPan = null,
            OnPointerCancel = _ => _mapPan = null,
            OnWheel = e =>
            {
                e.PreventDefault();
                e.StopPropagation();
                SetView(_view.ZoomAround(new Pt(_size.Width / 2, _size.Height / 2), _view.Zoom * WheelZoom(e)));
            },
            Children = [new DrawingSurface(DrawMinimap) { Ref = _map, Class = "pointer-events-none size-full" }],
        };
        return map;
    }

    // React Flow MiniMap pannable zoomable: the nodes as rounded blocks, the area outside the view masked, the view outlined in the accent.
    private void DrawMinimap(DrawingSurfacePaintContext context)
    {
        const float w = 200;
        const float h = 150;
        var p = TracePalette.Peek();
        var g = context.DrawingContext;
        var frame = new Rect(context.ContentBox.X, context.ContentBox.Y, w, h);
        g.Save();
        g.ClipRoundRect(new RoundRect(frame, 10));
        g.FillRect(frame, p.SurfaceSolid);
        var visible = _view.Visible(_size.Width, _size.Height);
        var bounds = _boxes.Count == 0 ? visible : WorldBounds().Union(visible);
        var viewScale = Math.Max(bounds.Width / w, bounds.Height / h);
        if (viewScale <= 0 || double.IsNaN(viewScale)) viewScale = 1;
        var offset = 5 * viewScale;
        var x0 = bounds.X - (viewScale * w - bounds.Width) / 2 - offset;
        var y0 = bounds.Y - (viewScale * h - bounds.Height) / 2 - offset;
        var k = w / (viewScale * w + 2 * offset);
        _mapScale = 1 / k;
        Rect Map(Box b) => new((float)(frame.X + (b.X - x0) * k), (float)(frame.Y + (b.Y - y0) * k), (float)(b.Width * k), (float)(b.Height * k));
        foreach (var box in _boxes.Values) g.FillRoundRect(new RoundRect(Map(box), (float)(10 * k)), TracePalette.WithAlpha(p.Label, 0.28));
        var view = Map(visible);
        var mask = TracePalette.WithAlpha(p.Dark ? Color.FromRgb(0x16, 0x16, 0x18) : Color.FromRgb(0xee, 0xf0, 0xf5), 0.55);
        var hole = view.Intersect(frame);
        if (hole.IsEmpty) g.FillRect(frame, mask);
        else
        {
            g.FillRect(Rect.FromLTRB(frame.Left, frame.Top, frame.Right, hole.Top), mask);
            g.FillRect(Rect.FromLTRB(frame.Left, hole.Bottom, frame.Right, frame.Bottom), mask);
            g.FillRect(Rect.FromLTRB(frame.Left, hole.Top, hole.Left, hole.Bottom), mask);
            g.FillRect(Rect.FromLTRB(hole.Right, hole.Top, frame.Right, hole.Bottom), mask);
        }
        g.StrokeRect(view, p.Accent, new AwAUI.Graphics.Stroke(2));
        g.Restore();
        g.StrokeRoundRect(new RoundRect(frame.Inflate(-0.25f), 10), p.Separator, new AwAUI.Graphics.Stroke(0.5f));
    }

    // ---- things that move by themselves

    // The clock runs only while something moves: dots, an animated edge, a breathing card.
    private void SyncFrames()
    {
        var needed = Root is not null && TraceUi.Animates(Root)
            && (_graph.Edges.Any(e => e.Animated || e.Flow is { Requests.Count: > 0 } or { Failed.Count: > 0 } or { Retry: true }) || _graph.Nodes.Any(TraceNodeView.Breathes));
        if (needed && _frames is null && Root?.Clock is { } clock)
        {
            _framesFrom = clock.Now;
            _frames = TraceUi.Every(Root, TimeSpan.FromMilliseconds(33), Frame);
        }
        else if (!needed) StopFrames();
    }

    private void StopFrames()
    {
        _frames?.Dispose();
        _frames = null;
        Breathe(null);
    }

    private void Frame()
    {
        _lines.InvalidatePaint();
        // 1.6 s ease-in-out
        Breathe((1 - Math.Cos((Root!.Clock!.Now - _framesFrom).TotalSeconds / 1.6 * 2 * Math.PI)) / 2);
    }

    private void Breathe(double? amount)
    {
        var p = TracePalette.Peek();
        var now = new HashSet<Element>();
        if (amount is { } breathe)
            foreach (var node in _graph.Nodes)
            {
                if (!TraceNodeView.Breathes(node) || _nodes.GetValueOrDefault(node.Id)?.Box.Current is not { } box) continue;
                box.SetStyleOverride("box-shadow", TraceNodeView.Shadow(node, node.Id == Selected, p, breathe));
                now.Add(box);
            }
        foreach (var done in _breathing)
            if (!now.Contains(done)) done.SetStyleOverride("box-shadow", null);
        _breathing.Clear();
        _breathing.UnionWith(now);
    }

    // ---- chrome

    private static Div Glass(TracePalette p, string cls, params Node?[] children) => new()
    {
        Class = Ui.Join("hairline absolute flex flex-row items-center border-[0.5px]", cls),
        Style = $"background:{TracePalette.Css(p.Glass)};border-color:{TracePalette.Css(p.GlassEdge)};box-shadow:0 4px 16px #00000014",
        Children = [.. children],
    };

    private Div Toolbar(TracePalette p) => Glass(p, "bottom-[15px] left-[15px] gap-0.5 rounded-[10px] p-1 text-[12px] text-foreground",
        Tool(Loc.T("traces.canvas.zoomOut"), "min-w-7", () => ZoomBy(1 / Viewport.ZoomStep), Ui.Icon(LucideIconKind.Minus, 16)),
        Tool(Loc.T("traces.canvas.fit"), "min-w-7 px-2 text-secondary", FitView, new PercentText { Percent = _percent }),
        Tool(Loc.T("traces.canvas.zoomIn"), "min-w-7", () => ZoomBy(Viewport.ZoomStep), Ui.Icon(LucideIconKind.Plus, 16)),
        Line(),
        Tool(Loc.T("traces.canvas.fit"), "gap-1.5 px-2", FitView, Ui.Icon(LucideIconKind.Maximize, 14), new Span { Children = [Loc.T("traces.canvas.fit")] }),
        Tool(Loc.T("traces.canvas.resetLayout"), "px-2", ResetLayout, new Span { Children = [Loc.T("traces.canvas.resetLayout")] }),
        Line(),
        new Div
        {
            Class = "mx-2 flex flex-row items-center gap-2",
            Children = [Ui.Toggle(TraceInspectorSwitch.On, TraceInspectorSwitch.Set, Loc.T("traces.canvas.details")), new Span { Children = [Loc.T("traces.canvas.details")] }],
        });

    private static Div Line() => new() { Class = "mx-0.5 h-4 w-px bg-border" };

    // canvas.tsx ToolbarButton: 28 px, 7 px corners, muted hover fill
    private static Node Tool(string label, string cls, Action clicked, params Node?[] children)
    {
        var button = new Button
        {
            AriaLabel = label,
            Class = Ui.Join("flex h-7 cursor-pointer flex-row items-center justify-center rounded-[7px] border-0 bg-transparent whitespace-nowrap outline-none hover:bg-surface-muted focus-visible:ring-2 focus-visible:ring-focus-ring", cls),
            OnClick = _ => clicked(),
            Children = [.. children],
        };
        button.Attributes["type"] = "button";
        return Ui.Tip(label, button);
    }

    // top-right: w-[300px], max-h-[calc(100%-170px)], surface-solid, 14 px corners, deep shadow, close button
    private Div InspectorPanel(InspectorModel model, TracePalette p) => new()
    {
        Class = "absolute right-3 top-3 flex max-h-[calc(100%-170px)] w-[300px] flex-col overflow-hidden rounded-panel border select-text",
        Style = $"background:{TracePalette.Css(p.SurfaceSolid)};border-color:{TracePalette.Css(p.Separator)};box-shadow:0 12px 32px #00000047",
        Children =
        [
            new Div
            {
                Class = "relative min-h-0 overflow-x-hidden overflow-y-auto p-3.5",
                Children =
                [
                    new TraceInspectorView { Model = model, Open = OpenRoute, ClientLabel = ClientLabel },
                    new Div
                    {
                        Class = "absolute right-2.5 top-2.5",
                        Children = [Tool(Loc.T("traces.canvas.close"), "size-6", () => TraceInspectorSwitch.Set(false), Ui.Icon(LucideIconKind.X, 16))],
                    },
                ],
            },
        ],
    };
}

/// <summary>The zoom in per cent: redrawn alone while the view moves.</summary>
internal sealed partial class PercentText : Component
{
    /// <summary>The zoom.</summary>
    public State<int> Percent { get; set; } = null!;

    /// <inheritdoc />
    protected override Node Build() => new Span { Class = "tabular-nums", Children = [$"{Percent.Value}%"] };
}

/// <summary>What a live dot under the pointer waits on (the <c>title</c> of live.tsx <c>LiveDot</c>), beside the pointer.</summary>
internal sealed partial class DotTip : Component
{
    /// <summary>The text and where the pointer is, or null.</summary>
    public State<(string Text, double X, double Y)?> Tip { get; set; } = null!;

    /// <inheritdoc />
    protected override Node Build() => Tip.Value is not { } tip ? new Fragment() : new Div
    {
        Class = "pointer-events-none absolute z-20 w-max max-w-[320px] rounded-[6px] border border-menu-edge bg-menu px-2 py-1 text-[12px] text-foreground shadow-floating",
        Style = $"left:{KitStyle.Px(tip.X + 12)};top:{KitStyle.Px(tip.Y + 16)}",
        Children = [tip.Text],
    };
}

/// <summary>Repaints a drawn layer found through its reference.</summary>
internal static class SurfaceRef
{
    /// <summary>Repaints the surface on the next frame; nothing while it is not in the tree.</summary>
    public static void InvalidatePaint(this Ref<Element> surface) => (surface.Current as DrawingSurfaceElement)?.InvalidatePaint();
}
