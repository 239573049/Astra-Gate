using System.Globalization;
using Astra.Api.Contracts;
using Astra.Desktop.Components.Requests;
using Astra.Desktop.Components.Traces;
using Astra.Desktop.Core.I18n;
using Astra.Desktop.Core.Traces;
using AwAUI;

namespace Astra.Desktop.Pages.Traces;

/// <summary>The most recent requests, to pick one to trace (request.tsx <c>RecentRequests</c>).</summary>
public sealed partial class RecentRequestsView : TraceModelView<RecentRequestsViewModel>
{
    /// <inheritdoc />
    protected override Node Render()
    {
        if (Model.IsLoading) return Ui.Loading(6);
        if (Model.Items.Count == 0) return Nothing(Loc.T("traces.request.none"));
        return Scrolling(Ui.Stack(8, Ui.Text(Loc.T("traces.request.pick"), 12, Ink.Secondary), Ui.Card(Ui.Divided(Model.Items.Select(r => (Node?)Row(r))))));
    }

    private Node Row(RequestSummaryDto r)
    {
        var s = Model.S;
        var status = r.HttpStatus?.ToString(CultureInfo.InvariantCulture) ?? r.Status;
        return Ui.Pressable(new Div
        {
            Class = "grid min-w-0 grid-cols-[150px_minmax(0,1fr)_minmax(0,1fr)_90px_80px] items-center gap-3",
            Children =
            [
                Ui.Text(s.DateTime(r.StartedAtUtc), 12.5, Ink.Secondary),
                Ui.Row(8, ClientIcon(s, r.ClientKind, 18), Ui.Text(ClientName(s, r.ClientKind), 12.5)),
                Ui.Text(r.RequestedModel ?? TraceFormat.Dash, 12.5),
                r.Status == "success" ? Ui.Text(status, 12.5, Ink.Secondary) : TraceUi.Text(status, 12.5, TracePalette.Current.Red),
                Ui.Text(TraceFormat.Ms(r.TotalMs), 12.5, cls: "text-right"),
            ],
        }, () => Model.Open(r.Id), "px-3.5 py-2 hover:bg-surface-muted", r.Id);
    }
}

/// <summary>
/// One request (request.tsx <c>RequestTraceView</c>): status / route / model / routing / tries / duration / first token / cost chips, the session link and "open in log", the
/// in-flight note, the legend, the canvas and the time bar; the request log's detail sheet.
/// </summary>
public sealed partial class RequestTraceView : TraceModelView<RequestTraceViewModel>
{
    private Action? _closeSheet;
    private bool _sheet;

    /// <inheritdoc />
    protected override void Attached()
    {
        base.Attached();
        var model = Model;
        model.Changed += SyncSheet;
        OnDetach(() =>
        {
            model.Changed -= SyncSheet;
            _closeSheet?.Invoke();
        });
        SyncSheet();
    }

    private void SyncSheet()
    {
        if (Model.LogOpen && !_sheet) _ = ShowLogAsync(Model);
    }

    private async Task ShowLogAsync(RequestTraceViewModel model)
    {
        _sheet = true;
        await Overlays.ShowAsync(() => new RequestDetailSheet { Context = model.S.Ctx, Id = model.Id, TimeZone = model.S.TimeZone, Shown = close => _closeSheet = close });
        _sheet = false;
        _closeSheet = null;
        model.SetLogOpen(false);
    }

    /// <inheritdoc />
    protected override Node Render()
    {
        var s = Model.S;
        if (Model.IsLoading) return Ui.Loading(6);
        if (Model.IsError) return TraceUi.Error(Model.Error);
        if (Model.Data is not { } data) return Nothing(Loc.T("traces.request.notFound"), Ui.Link(Loc.T("traces.request.pick"), Model.Back));
        var p = TracePalette.Current;
        return Column(
            TopLine(Chips(s, data),
                string.IsNullOrEmpty(data.Request.SessionKey) ? null : Ui.Link($"{Loc.T("traces.request.openSession")} →", Model.OpenSession, 12.5),
                Ui.Button(Loc.T("traces.openInLog"), () => Model.SetLogOpen(true))),
            data.InFlight ? Ui.Card(Ui.Text(Loc.T("traces.request.inFlight"), 12.5, Ink.Secondary, wrap: true), 12, "shrink-0") : null,
            new Div
            {
                Class = "flex min-w-0 shrink-0 flex-row flex-wrap items-center gap-x-4 gap-y-1",
                Children =
                [
                    TraceUi.Legend(Loc.T("traces.request.legend.request"), LegendMark.Line, p.Label3), TraceUi.Legend(Loc.T("traces.request.legend.response"), LegendMark.Line, p.Accent),
                    TraceUi.Legend(Loc.T("traces.request.legend.failed"), LegendMark.DashedLine, p.Red),
                ],
            },
            data.Spans.Count == 0 ? null : new TraceCanvas
            {
                Key = "canvas", Graph = Model.Graph, ClientLabel = s.ClientLabel, Selected = Model.Selected, Inspector = Model.Inspector, OpenRoute = s.Open, SelectRequested = Model.Select,
            },
            Model.TimeBar is { } bar ? TimeBarView.Create(bar) : null);
    }

    private IEnumerable<Node?> Chips(TraceViewServices s, TraceRequestDto data)
    {
        var p = TracePalette.Current;
        var r = data.Request;
        var brand = Model.Brand;
        return
        [
            TraceUi.Chip(TraceUi.Dot(r.Status == "success" ? p.Green : data.InFlight ? p.Orange : p.Red), TraceUi.Bold(data.InFlight ? Loc.T("traces.request.pending") : r.Status),
                r.HttpStatus is { } http ? TraceUi.Plain(http.ToString(CultureInfo.InvariantCulture)) : null),
            TraceUi.Chip(ClientIcon(s, r.ClientKind, 16), TraceUi.Plain(ClientName(s, r.ClientKind) + " →"), brand is null ? null : BrandIcon.Provider(brand.Name, brand.Icon, 16),
                TraceUi.Bold(brand?.Name ?? r.ProviderName ?? TraceFormat.Dash)),
            TraceUi.Chip(TraceUi.Plain(r.RequestedModel ?? TraceFormat.Dash)),
            Model.Decision is not { } d ? null : TraceUi.Chip(TraceUi.Plain(Loc.T("traces.node.routing") + " ·"), TraceUi.Bold(d.Grade ?? TraceFormat.Dash),
                d.Source is null ? null : TraceUi.Plain("· " + TraceAnalysis.RouteSourceLabel(d.Source, s.T))),
            Model.Attempts > 1 ? TraceUi.Chip(TraceUi.Plain(Loc.T("traces.session.tries", ("count", Model.Attempts)))) : null,
            TraceUi.Chip(TraceUi.Plain(Loc.T("traces.kv.duration")), TraceUi.Bold(TraceFormat.Ms(r.TotalMs))),
            r.TtftMs is > 0 ? TraceUi.Chip(TraceUi.Plain(Loc.T("traces.kv.firstToken")), TraceUi.Bold(TraceFormat.Ms(r.TtftMs))) : null,
            TraceUi.Chip(TraceUi.Bold(TraceFormat.Nanos(r.CostNanoUsd))),
        ];
    }
}
