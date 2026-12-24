using Astra.Api.Contracts;
using Astra.Desktop.Components.Traces;
using Astra.Desktop.Core.I18n;
using Astra.Desktop.Core.Traces;
using AwAUI;

namespace Astra.Desktop.Pages.Traces;

/// <summary>The sessions list (session.tsx <c>SessionsList</c>): the client filter chip, the range picker, a row per session.</summary>
public sealed partial class SessionsListView : TraceModelView<SessionsListViewModel>
{
    /// <inheritdoc />
    protected override Node Render()
    {
        var s = Model.S;
        Node body;
        if (Model.IsLoading) body = Ui.Loading(6);
        else if (Model.IsError) body = TraceUi.Error(Model.Error);
        else if (Model.Data is not { Count: > 0 } sessions) body = Nothing(Loc.T("traces.sessions.empty"));
        else body = Ui.Card(Ui.Divided(sessions.Select(x => (Node?)Row(s, x))));
        return Scrolling(
            TopLine([Model.Client is { } client ? ClientFilter(s, client) : null],
                Ui.Segmented(TraceQueries.SessionRanges.Select(r => (r, Loc.T("traces.range." + r))), Model.Range, r => Model.Set("range", r), Loc.T("traces.range.label"))),
            body);
    }

    private Node ClientFilter(TraceViewServices s, string client) => Ui.Pressable(
        TraceUi.Chip(ClientIcon(s, client, 16), new Span { Class = "text-foreground", Children = [$"{s.ClientLabel(client)} ×"] }), () => Model.Set("client", null), "rounded-full", $"{s.ClientLabel(client)} ×");

    private Node Row(TraceViewServices s, TraceSessionDto x)
    {
        var p = TracePalette.Current;
        var errors = Loc.T("traces.sessions.errors", ("count", x.Errors));
        return Ui.Pressable(new Div
        {
            Class = "grid min-w-0 grid-cols-[minmax(0,1.6fr)_minmax(0,1fr)_minmax(0,1fr)_minmax(0,1fr)_minmax(0,1fr)] items-center gap-3",
            Children =
            [
                Ui.Row(10, ClientIcon(s, x.ClientKind, 26), Ui.Grow(Ui.Stack(0, Ui.Text(ClientName(s, x.ClientKind), 12.5, weight: Weight.Medium), Ui.Text(x.SessionKey, 11, Ink.Secondary, mono: true)))),
                x.Active ? TraceUi.Text($"● {Loc.T("traces.sessions.active")}", 12.5, p.Green) : Ui.Text(s.DateTime(x.LastAtUtc), 12.5, Ink.Secondary),
                Ui.Text(Loc.T("traces.sessions.turnsCalls", ("turns", x.Turns), ("calls", x.Requests)), 12.5),
                x.Errors > 0 ? TraceUi.Text(errors, 12.5, p.Red) : Ui.Text(errors, 12.5, Ink.Secondary),
                Ui.Text(TraceFormat.Nanos(x.CostNanoUsd), 12.5),
            ],
        }, () => Model.Open(x.SessionKey), "px-3.5 py-2.5 hover:bg-surface-muted", x.SessionKey);
    }
}

/// <summary>
/// One session (session.tsx <c>SessionView</c>): chips (client, the agent's status, turns and calls, providers, cost), the anomaly jump, expand-all, the turn picker and the
/// canvas / timeline switch; the legend; the view; the turn's time bar.
/// </summary>
public sealed partial class SessionTraceView : TraceModelView<SessionViewModel>
{
    private TraceLiveContext? _live;

    /// <inheritdoc />
    protected override Node Render()
    {
        var s = Model.S;
        _live ??= new TraceLiveContext(s.Live, s.NowMs, Model.OpenRequest);
        if (Model.IsLoading) return Ui.Loading(6);
        if (Model.IsError) return TraceUi.Error(Model.Error);
        if (Model.Data is not { } data) return Nothing(Loc.T("traces.session.notFound"), Ui.Link(Loc.T("traces.session.back"), Model.Back));
        var time = Model.TimeBar;
        var graph = Model.Graph;
        return Column(TopLine(Chips(s, data.Session), [.. Controls(data, graph)]), Legend(), Main(s, graph),
            time.Bar is { } bar ? TimeBarView.Create(bar) : null,
            time.Overhead is { } overhead ? Ui.Text(overhead, 11.5, Ink.Secondary, cls: "-mt-1 shrink-0") : null);
    }

    private IEnumerable<Node?> Chips(TraceViewServices s, TraceSessionDto x) =>
    [
        TraceUi.Chip(ClientIcon(s, x.ClientKind, 16), TraceUi.Bold(ClientName(s, x.ClientKind)),
            x.Active ? TraceUi.Text($"● {Loc.T("traces.sessions.active")}", 12, TracePalette.Current.Green) : null),
        x.Active || Model.State.Pending.Count > 0 ? new AgentStatusChip { Key = "agent", Model = Model } : null,
        TraceUi.Chip(TraceUi.Plain(Loc.T("traces.sessions.turnsCalls", ("turns", x.Turns), ("calls", x.Requests)))),
        .. x.ProviderIds.Select(id => s.Brands.TryGetValue(id, out var b) ? TraceUi.Chip(BrandIcon.Provider(b.Name, b.Icon, 16), TraceUi.Plain(b.Name)) : null),
        TraceUi.Chip(TraceUi.Bold(TraceFormat.Nanos(x.CostNanoUsd))),
    ];

    private IEnumerable<Node?> Controls(TraceSessionDetailDto data, SessionGraph graph)
    {
        var p = TracePalette.Current;
        var state = Model.State;
        var groups = SessionPageLogic.GroupIds(graph);
        return
        [
            graph.Anomalies.Count == 0 ? null
                : Pill(Loc.T("traces.session.nextAnomaly", ("count", graph.Anomalies.Count)), Model.NextAnomaly, "border hover:bg-danger/10",
                    $"color:{TracePalette.Css(p.Red)};border-color:{TracePalette.Css(TracePalette.Mix(p.Red, 0.45, p.Separator))}"),
            state.View != SessionView.Canvas || groups.Count == 0 ? null
                : Pill(Loc.T("traces.session.expandAll"), () => Model.Expand(groups), "border-0 hover:bg-surface-muted", $"color:{TracePalette.Css(p.Accent)}"),
            data.Turns.Count == 0 && state.LiveTurn is null ? null
                : Ui.Choice(Model.TurnOptions.Select(o => (o.Value, o.Label)), state.TurnId, Model.SetTurn, 230, Loc.T("traces.session.turnPicker")),
            Ui.Segmented([("canvas", Loc.T("traces.session.view.canvas")), ("timeline", Loc.T("traces.session.view.timeline"))], state.View == SessionView.Timeline ? "timeline" : "canvas", Model.SetView,
                Loc.T("traces.session.viewLabel")),
        ];
    }

    private static Button Pill(string text, Action clicked, string cls, string style)
    {
        var button = new Button
        {
            Class = Ui.Join("h-7 cursor-pointer rounded-full bg-transparent px-3 text-[12px] whitespace-nowrap outline-none focus-visible:ring-2 focus-visible:ring-focus-ring", cls),
            Style = style,
            OnClick = _ => clicked(),
            Children = [text],
        };
        button.Attributes["type"] = "button";
        return button;
    }

    private Div Legend()
    {
        var p = TracePalette.Current;
        var legend = new Div
        {
            Class = "flex min-w-0 shrink-0 flex-row flex-wrap items-center gap-x-4 gap-y-1",
            Children = [Ui.Text(Loc.T("traces.session.turn", ("n", Model.State.TurnIndex + 1)), 11.5, Ink.Secondary)],
        };
        if (Model.State.View == SessionView.Canvas)
        {
            legend.Children.Add(TraceUi.Legend(Loc.T("traces.session.legend.exact"), LegendMark.Line, p.Label3));
            legend.Children.Add(TraceUi.Legend(Loc.T("traces.session.legend.inferred"), LegendMark.DashedLine, p.Accent2));
            legend.Children.Add(TraceUi.Legend(Loc.T("traces.session.legend.tool"), LegendMark.Pill, p.Label3));
        }
        else
        {
            legend.Children.Add(TraceUi.Legend(Loc.T("traces.phase.wait"), LegendMark.Swatch, p.Phase(PhaseKind.Wait)));
            legend.Children.Add(TraceUi.Legend(Loc.T("traces.phase.think"), LegendMark.Swatch, p.Phase(PhaseKind.Think)));
            legend.Children.Add(TraceUi.Legend(Loc.T("traces.phase.write"), LegendMark.Swatch, p.Phase(PhaseKind.Write)));
            legend.Children.Add(TraceUi.Legend(Loc.T("traces.phase.tool"), LegendMark.Swatch, p.Phase(PhaseKind.Tool)));
        }
        return legend;
    }

    private Node Main(TraceViewServices s, SessionGraph graph)
    {
        var state = Model.State;
        if (state.Calls.Count == 0 && state.Pending.Count == 0) return new Div { Class = "min-h-0 flex-1", Children = [Nothing(Loc.T("traces.session.empty"))] };
        if (state.View == SessionView.Canvas)
            return new TraceCanvas
            {
                // a new turn is a new layout: fitted again
                Key = "canvas:" + state.TurnId, Graph = graph, Live = _live, ClientLabel = s.ClientLabel, Selected = Model.Selected, Inspector = Model.Inspector, OpenRoute = s.Open,
                SelectRequested = Model.Select, WidthChanged = Model.SetWidth, Focus = Model.Focus,
            };
        return new TraceTimelineView
        {
            Key = "timeline", Selected = Model.Selected, SelectRequested = Model.SelectRow, Inspector = Model.Inspector, OpenRoute = s.Open, ClientLabel = s.ClientLabel, Focus = Model.Focus,
            Timeline = TimelineBuilder.Build(state.Calls, state.Spans, s.T, state.Pending.Select(r => s.Live.Get(r.Id) ?? r).ToList(), s.NowMs()),
        };
    }
}

/// <summary>The agent's status (session.tsx <c>AgentStatusChip</c>): what the call in flight or the last call left it doing, and for how long, ticking.</summary>
internal sealed partial class AgentStatusChip : TraceModelView<SessionViewModel>
{
    /// <inheritdoc />
    protected override void Attached()
    {
        base.Attached();
        if (Root is { } root) OnDetach(TraceUi.Every(root, TimeSpan.FromSeconds(1), Refresh).Dispose);
    }

    /// <inheritdoc />
    protected override Node Render()
    {
        if (Model.AgentStatus is not { } status) return new Fragment();
        var p = TracePalette.Current;
        var color = status.Kind switch
        {
            AgentStatusKind.Upstream or AgentStatusKind.Waiting => p.Phase(PhaseKind.Wait),
            AgentStatusKind.Thinking => p.Phase(PhaseKind.Think),
            AgentStatusKind.Writing => p.Phase(PhaseKind.Write),
            AgentStatusKind.Tool or AgentStatusKind.Tools => p.Phase(PhaseKind.Tool),
            AgentStatusKind.Idle => p.TextMuted,
            _ => p.Red,
        };
        return TraceUi.Chip(TraceUi.Dot(color, 8, status.Busy), TraceUi.Plain(Loc.T("traces.agent.label")), TraceUi.Bold(status.Text(Model.S.T)),
            status.Model is { } m ? TraceUi.Plain(TraceFormat.ShortModel(m)) : null, TraceUi.Plain(TraceFormat.Since(Model.S.NowMs() - status.Since)));
    }
}
