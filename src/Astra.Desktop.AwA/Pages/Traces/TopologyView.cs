using System.Globalization;
using Astra.Desktop.Components.Traces;
using Astra.Desktop.Core.I18n;
using Astra.Desktop.Core.Traces;
using AwAUI;

namespace Astra.Desktop.Pages.Traces;

/// <summary>
/// The topology (topology.tsx <c>TopologyView</c>): headline chips, the live legend, the activity feed's toggle, the range picker, the canvas (each provider's accounts as
/// rows) and, beside it, the feed. Hovering a feed card highlights its path; while anything is in the live feed the view redraws every second so a refusal stops bouncing and
/// a switch note leaves the hub on time.
/// </summary>
public sealed partial class TopologyView : TraceModelView<TopologyViewModel>
{
    private TraceLiveContext? _live;
    private ActivityRailActions? _actions;

    /// <inheritdoc />
    protected override void Attached()
    {
        base.Attached();
        if (Root is not { } root) return;
        var model = Model;
        var tick = TraceUi.Every(root, TimeSpan.FromSeconds(1), () =>
        {
            if (model.S.Live.List.Count > 0) model.Tick();
        });
        OnDetach(tick.Dispose);
    }

    /// <inheritdoc />
    protected override Node Render()
    {
        var s = Model.S;
        _live ??= new TraceLiveContext(s.Live, s.NowMs, id => s.Open(TraceRoutes.Request(id)));
        _actions ??= new ActivityRailActions(Model.NameOf, s.NowMs, Model.Hover, id => s.Open(TraceRoutes.Request(id)), Model.SetContent, s.ClientLabel);
        return Column(
            TopLine([.. Chips(), Legend()], RailToggle(),
                Ui.Segmented(TraceQueries.TopologyRanges.Select(r => (r, Loc.T("traces.range." + r))), Model.Range, Model.SetRange, Loc.T("traces.range.label"))),
            new Div
            {
                Class = "flex min-h-0 min-w-0 flex-1 flex-row gap-3",
                Children =
                [
                    new Div { Class = "flex min-h-0 min-w-0 flex-1 flex-col", Children = [Main(s)] },
                    !Model.Rail ? null : new ActivityRailView
                    {
                        Key = "rail", Actions = _actions, Items = Model.Items, ContentOn = Model.ContentOn, ContentReady = Model.ContentReady, Highlighted = Model.Hovered?.Id,
                    },
                ],
            });
    }

    private Node Main(TraceViewServices s)
    {
        if (Model.IsLoading) return Ui.Loading(6);
        if (Model.IsError) return TraceUi.Error(Model.Error);
        if (Model.IsEmpty)
            return new Div { Class = Ui.Join(Ui.CardClass, "flex min-h-0 flex-1 items-center justify-center p-10 text-center text-[13px] text-secondary"), Children = [Loc.T("traces.topology.empty")] };
        return new TraceCanvas
        {
            Key = "canvas", LayoutKey = "topology", Graph = Model.Graph, Live = _live, ClientLabel = s.ClientLabel, Selected = Model.Selected, Inspector = Model.Inspector,
            OpenRoute = s.Open, SelectRequested = Model.Select,
        };
    }

    private IEnumerable<Node?> Chips()
    {
        if (Model.Data is not { } data) return [];
        var g = data.Gateway;
        return
        [
            TraceUi.Chip(TraceUi.Dot(TracePalette.Current.Green), TraceUi.Bold(TraceFormat.Num(g.Requests)),
                TraceUi.Plain(Loc.T("traces.topology.requestsIn", ("window", Loc.T("traces.range." + Model.Range))))),
            TraceUi.Chip(Model.InFlight > 0 ? TraceUi.LivePulse() : null, TraceUi.Plain(Loc.T("traces.kv.inFlight")), TraceUi.Bold(Model.InFlight.ToString(CultureInfo.InvariantCulture))),
            TraceUi.Chip(TraceUi.Plain(Loc.T("traces.kv.errorRate")), TraceUi.Bold(TopologyPageLogic.ErrorRate(g))),
            TraceUi.Chip(TraceUi.Plain(Loc.T("traces.kv.overheadP95")), TraceUi.Bold(TraceFormat.Us(g.OverheadP95Us))),
        ];
    }

    // It gives way below 1024 px of window width.
    private static Div Legend()
    {
        var p = TracePalette.Current;
        return new Div
        {
            Class = "flex min-w-0 flex-row flex-wrap items-center gap-x-3 gap-y-1 max-lg:hidden",
            Children =
            [
                Ui.Text(Loc.T("traces.topology.legend"), 11.5, Ink.Secondary),
                TraceUi.Legend(Loc.T("traces.cause.user"), LegendMark.Dot, TracePalette.Cyan),
                TraceUi.Legend(Loc.T("traces.cause.tool_result"), LegendMark.Ring, p.Green),
                TraceUi.Legend(Loc.T("traces.live.legend.think"), LegendMark.Dot, p.Accent2),
                TraceUi.Legend(Loc.T("traces.live.legend.write"), LegendMark.Dot, p.Accent),
                TraceUi.Legend(Loc.T("traces.live.legend.tool"), LegendMark.Dot, p.Green),
                TraceUi.Legend(Loc.T("traces.live.legend.retry"), LegendMark.Dot, p.Orange),
                TraceUi.Legend(Loc.T("traces.live.legend.failed"), LegendMark.Dot, p.Red),
            ],
        };
    }

    // topology.tsx: a 28 px button, pressed while the feed shows
    private Button RailToggle()
    {
        var p = TracePalette.Current;
        var button = new Button
        {
            Class = Ui.Join("h-7 cursor-pointer rounded-[8px] border px-2.5 text-[12px] whitespace-nowrap outline-none focus-visible:ring-2 focus-visible:ring-focus-ring", Model.Rail ? "text-foreground" : "text-secondary"),
            Style = $"border-color:{TracePalette.Css(p.Separator)};background:{(Model.Rail ? TracePalette.Css(p.SurfaceSolid) : "transparent")}",
            OnClick = _ => Model.ToggleRail(),
            Children = [Loc.T("traces.activity.toggle")],
        };
        button.Attributes["type"] = "button";
        button.Attributes["aria-pressed"] = Model.Rail ? "true" : "false";
        return button;
    }
}
