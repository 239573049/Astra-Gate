using Astra.Api.Contracts;
using Astra.Desktop.Components.Overview;
using Astra.Desktop.Components.Requests;
using Astra.Desktop.Components.Tokens;
using Astra.Desktop.Core.Api;
using Astra.Desktop.Core.I18n;
using Astra.Desktop.Core.Overview;
using Astra.Desktop.Platform;
using Astra.Desktop.PluginUi;
using Astra.Desktop.Views;
using ActivityHeatmapModel = Astra.Desktop.Core.Overview.ActivityHeatmapModel;

namespace Astra.Desktop.Pages.Overview;

/// <summary>
/// The overview's body (web <c>OverviewPage</c> markup): a toolbar (client filter, token filter, range), the activity card, the number cards, then either
/// the empty state or the trend card and the breakdown tabs. Every section is a <see cref="QueryHost{T}"/> on the query of the current filters, so a late
/// answer rebuilds only its own section.
/// </summary>
public sealed partial class OverviewView : PageView<OverviewPage>
{
    private Task? _sheet;

    /// <inheritdoc />
    protected override void Attached()
    {
        base.Attached();
        var overlays = Overlays;
        void OnBill() => _sheet = overlays.ShowAsync(() => new DailyBillSheet { Bill = Page.Bill(), Feedback = Page.Feedback });
        void OnRequest(string id) => _sheet = overlays.ShowAsync(() => new RequestDetailSheet { Context = Page.Context!, Id = id });
        Page.BillRequested += OnBill;
        Page.RequestRequested += OnRequest;
        OnDetach(() =>
        {
            Page.BillRequested -= OnBill;
            Page.RequestRequested -= OnRequest;
            // A sheet of this page does not outlive it.
            if (_sheet is { IsCompleted: false }) overlays.CloseAll();
        });
    }

    /// <inheritdoc />
    protected override Node HeaderActions() => Ui.Row(8,
        Ui.Button(Loc.T("bill.generate"), () => Page.OpenBill(), icon: LucideIconKind.ReceiptText, size: ControlSize.Medium),
        new RefreshStatsButton { Page = Page });

    /// <inheritdoc />
    protected override Node Body() => new Div
    {
        Class = "flex min-w-0 flex-col",
        Children =
        [
            new OverviewToolbar { Page = Page },
            new Div { Class = "mb-3 min-w-0", Children = [Card(Loc.T("overview.activity"), Section(Page.Activity(), 3, Heatmap))] },
            new QueryHost<StatsSummaryDto>
            {
                Query = Page.Summary(),
                Content = q => q.Data is { } s ? Ui.Stats(OverviewShaping.Cards(s, RangeLabel, T), 6) : q.IsError ? Ui.Card(Ui.ErrorState(q.Error?.Message)) : Ui.Loading(4),
            },
            new Div { Class = "mt-4 min-w-0", Children = [new QueryHost<StatsSummaryDto> { Query = Page.Summary(), Content = Lower }] },
            PluginShell.Slot("overview.cards"),
        ],
    };

    private static string T(string key, params (string Name, object? Value)[] args) => Loc.T(key, args);

    private string RangeLabel => Loc.T(StatsRange.LabelKey(Page.Range));

    private static Node Card(string title, Node body)
        => Ui.Card(new Div { Class = "min-w-0 p-5", Children = [Ui.Text(title, 13, weight: Weight.Medium, cls: "mb-3"), body] });

    /// <summary>A section over one query: its data, its error, or <paramref name="lines"/> placeholder lines.</summary>
    private static Node Section<TData>(Query<TData> query, int lines, Func<TData, Node> content) where TData : class => new QueryHost<TData>
    {
        Query = query,
        Content = q => q.Data is { } data ? content(data) : q.IsError ? Ui.ErrorState(q.Error?.Message) : Ui.Loading(lines),
    };

    private Node Heatmap(List<DailyActivityDto> data) => new ActivityHeatmapView
    {
        Model = ActivityHeatmapModel.Build(data, OverviewPage.ActivityDays, Page.Now, Loc.Language),
        Label = Loc.T("overview.activity"),
        Summary = OverviewShaping.ActivitySummary(data, OverviewPage.ActivityDays, Page.Now, T),
        Less = Loc.T("overview.activityLegend.less"),
        More = Loc.T("overview.activityLegend.more"),
        Unit = Loc.T("overview.activityUnit"),
        None = Loc.T("overview.activityNone"),
    };

    // ---------- empty / trend + breakdown ----------

    private Node Lower(Query<StatsSummaryDto> q) => OverviewShaping.EmptyOf(q.Data, Page.ClientKind, Page.TokenId) switch
    {
        OverviewEmpty.None => Ui.Stack(16, new TrendCard { Page = Page, Measure = Page.Measure, Range = Page.Range }, Breakdown()),
        OverviewEmpty.Client => Ui.Card(Ui.Empty(
            Loc.T("overview.clientEmpty.title", ("client", ClientCatalog.Name(Page.ClientKind!))), Loc.T("overview.clientEmpty.detail", ("range", RangeLabel)),
            BrandIcon.Client(Page.ClientKind!, 32))),
        OverviewEmpty.Token => Ui.Card(Ui.Empty(
            Loc.T("overview.tokenEmpty.title", ("token", Page.TokenName)), Loc.T("overview.tokenEmpty.detail", ("range", RangeLabel)), LucideIconKind.Activity)),
        // The gateway address the user points their tools at; shown once the settings are known.
        OverviewEmpty.Everything => Ui.Card(Ui.Empty(Loc.T("overview.empty.title"), Loc.T("overview.empty.detail"), LucideIconKind.Activity,
            new QueryHost<SettingsDto>
            {
                Query = Page.Settings,
                Content = s => s.Data is { } d ? Address(d.GatewayBaseUrl + "/v1") : null,
            })),
        _ => throw new InvalidOperationException(),
    };

    // Arc's code block has its copy button in English and numbers its lines.
    private static Node Address(string url) => new Div
    {
        Class = "mt-1 overflow-hidden rounded-[10px] border border-border bg-surface text-left",
        Children =
        [
            new Div
            {
                Class = "flex flex-row items-center gap-2 border-b border-border-subtle py-1.5 pr-1.5 pl-3",
                Children =
                [
                    Ui.Icon(LucideIconKind.FileCode, 14, Ink.Muted), Ui.Text(Loc.T("settings.gatewayUrl"), 12, weight: Weight.Medium), Ui.Text("text", 11, Ink.Muted, mono: true, cls: "mr-6"),
                    Ui.CopyButton(url),
                ],
            },
            new Div { Class = "px-4 py-3", Children = [Ui.Selectable(url, 12, mono: true)] },
        ],
    };

    private Node Breakdown()
    {
        var section = Page.Section;
        TabsTrigger Tab(string key, string label) => new() { Value = key, Class = "min-w-[86px]", Children = [Loc.T(label)] };
        // "View all" sits at the right edge of the tab row, only on the requests tab.
        var viewAll = section != "requests" ? null : new Button
        {
            Class = "inline-flex cursor-pointer items-center gap-1 border-0 bg-transparent p-0 text-[12px] text-secondary outline-none hover:text-accent focus-visible:text-accent",
            OnClick = _ => Page.OpenRequests(),
            Children = [Loc.T("overview.viewAll"), Ui.Icon(LucideIconKind.ArrowRight)],
        };
        return new Tabs
        {
            Value = section,
            ValueChanged = key => Page.Section = key,
            Class = "min-w-0",
            Children =
            [
                Ui.Split(new TabsList { Children = [Tab("requests", "nav.requests"), Tab("providers", "nav.providers"), Tab("models", "nav.models"), Tab("tokens", "nav.tokens")] }, viewAll),
                new TabsContent
                {
                    // A tab's content is a view of its own, so another tab starts fresh (sorting, loading).
                    Key = section,
                    Value = section,
                    Class = "mt-1 min-w-0",
                    Children =
                    [
                        section switch
                        {
                            "providers" => Section(Page.ByProvider(), 3, d => Rows(Loc.T("nav.providers"), Loc.T("requests.col.provider"), StatsMath.BreakdownRows(d))),
                            "models" => Section(Page.TopModels(), 3, d => Models(OverviewShaping.ModelRows(d))),
                            "tokens" => Section(Page.ByToken(), 3, d => Rows(Loc.T("nav.tokens"), Loc.T("overview.by.token"), StatsMath.BreakdownRows(d))),
                            _ => Section(Page.Requests(), 4, d => Requests(OverviewShaping.LogRows(d.Items, T))),
                        },
                    ],
                },
            ],
        };
    }

    // ---------- tables ----------

    private Node Requests(List<LogRow> rows)
    {
        var zone = TimeSpan.FromMinutes(Page.Now.OffsetMinutes);
        var now = Page.Context!.Clock.Now;
        // Token counts are meaningless when the upstream reported no usage: those cells show a dash.
        Column<LogRow> Usage(string header, string key, Func<LogRow, long> value, string width, bool cache = false) => new(header, key, r => value(r), Width: width, Numeric: true,
            Cell: r => Ui.Text(OverviewShaping.UsageCell(r.Request, cache && value(r) == 0 ? StatsFormat.Dash : StatsFormat.Tokens(value(r), true)),
                cls: r.Request.UsageSource == "missing" ? "tabular-nums opacity-50" : "tabular-nums"));
        return Ui.Table(Loc.T("nav.requests"), rows, r => r.Id,
        [
            new(Loc.T("requests.col.time"), "time", r => r.Time, r => StatsFormat.Time(r.Time, now, zone, Loc.Language), Width: "92px"),
            new(Loc.T("requests.col.client"), "client", r => r.Client, Width: "150px", Cell: r => Ui.Row(6,
                r.Request.ClientKind is { } kind && ClientCatalog.Known(kind) ? BrandIcon.Client(kind, 16, glyph: true) : null, Ui.Text(r.Client))),
            new(Loc.T("requests.col.provider"), "provider", r => r.Provider, r => string.IsNullOrEmpty(r.Provider) ? StatsFormat.Dash : r.Provider, Width: "140px"),
            new(Loc.T("requests.col.model"), "model", r => r.Model, Cell: Model),
            Usage(Loc.T("overview.col.input"), "input", r => r.Input, "84px"),
            Usage(Loc.T("overview.col.output"), "output", r => r.Output, "84px"),
            Usage(Loc.T("overview.col.cacheHit"), "cache", r => r.Cache, "104px", cache: true),
            // A request the upstream reported no usage for is billed on an estimate: its cost reads in the warning color.
            new(Loc.T("requests.col.cost"), "cost", r => r.CostNanos, Width: "104px", Numeric: true,
                Cell: r => Ui.Text(StatsFormat.Nanos(r.CostNanos), ink: r.Request.UsageSource == "missing" ? Ink.Warning : Ink.Foreground, cls: "tabular-nums")),
            new(Loc.T("overview.col.speed"), "speed", r => r.Speed, Width: "116px", Numeric: true,
                Cell: r => Ui.Text(StatsFormat.Tps(r.Speed), ink: Ink.Secondary, wrap: true, cls: "text-right leading-[16px] tabular-nums")),
        ], Loc.T("common.noData"), cls: "sticky-table");
    }

    private Node Model(LogRow r) => Ui.Pressable(
        Ui.Row(8,
            Ui.Tip(r.Model, Ui.Text(r.Model.Length == 0 ? StatsFormat.Dash : r.Model, 12, mono: true)),
            OverviewShaping.FailureTone(r.Request.Status) is { } tone ? new Div { Class = "shrink-0", Children = [Ui.Badge(Loc.T("status." + r.Request.Status), tone)] } : null),
        () => Page.OpenRequest(r.Id), "min-w-0 rounded-[4px]", Loc.T("requests.openDetail", ("model", r.Model.Length == 0 ? r.Id : r.Model)));

    private static Node Rows(string caption, string nameLabel, List<BreakdownRow> rows)
        => Ui.Table(caption, rows, r => r.Key, Columns<BreakdownRow>(nameLabel, r => r.Key, r => r.Requests, r => r.Tokens, r => r.CostUsd, r => r.Share), Loc.T("common.noData"), "costUsd", true, cls: "sticky-table");

    private static Node Models(List<ModelBreakdownRow> rows)
        => Ui.Table(Loc.T("overview.topModels"), rows, r => r.Key,
            Columns<ModelBreakdownRow>(Loc.T("requests.col.model"), r => r.Key, r => r.Requests, r => r.Tokens, r => r.CostUsd, r => r.Share,
                new Column<ModelBreakdownRow>(Loc.T("usage.hitRate"), "cacheHit", r => r.CacheHit, Width: "136px", Numeric: true,
                    Cell: r => r.CacheHit < 0 ? Ui.Text(StatsFormat.Dash, ink: Ink.Muted) : Ui.Text(StatsFormat.Percent(r.CacheHit), cls: "tabular-nums"))),
            Loc.T("common.noData"), "costUsd", true, cls: "sticky-table");

    private static List<Column<TRow>> Columns<TRow>(
        string nameLabel, Func<TRow, string> key, Func<TRow, long> requests, Func<TRow, long> tokens, Func<TRow, decimal> cost, Func<TRow, double> share, Column<TRow>? extra = null)
        =>
        [
            new(nameLabel, "key", r => key(r), Cell: r => Ui.Text(key(r), 12, mono: true)),
            new(Loc.T("overview.requests"), "requests", r => requests(r), r => StatsFormat.Tokens(requests(r)), Width: "110px", Numeric: true),
            new(Loc.T("overview.tokens"), "tokens", r => tokens(r), r => StatsFormat.Tokens(tokens(r), true), Width: "110px", Numeric: true),
            .. extra is null ? (Column<TRow>[])[] : [extra],
            new(Loc.T("overview.cost"), "costUsd", r => cost(r), r => StatsFormat.Usd(cost(r)), Width: "110px", Numeric: true),
            new(Loc.T("overview.col.share"), "share", r => share(r), Width: "150px", Numeric: true, Cell: r => ShareBar(share(r))),
        ];

    /// <summary>A share as a thin bar plus its percentage (web <c>ShareBar</c>).</summary>
    private static Node ShareBar(double ratio) => new Div
    {
        Class = "flex flex-row items-center justify-end gap-2",
        Children =
        [
            new Div
            {
                Class = "h-1.5 w-16 shrink-0 overflow-hidden rounded-[3px] bg-surface-muted",
                Children = [new Div { Class = "h-full rounded-[3px] bg-brand", Style = $"width:{KitStyle.Px(Math.Clamp(ratio, 0, 1) * 64)}" }],
            },
            Ui.Text(StatsFormat.Percent(ratio), cls: "w-12 shrink-0 text-right tabular-nums"),
        ],
    };
}

/// <summary>The toolbar's refresh button: its icon turns while a stats query loads, without rebuilding the page.</summary>
internal sealed partial class RefreshStatsButton : View
{
    public OverviewPage? Page { get; set; }

    protected override void Attached()
    {
        if (Page is not { } page) return;
        page.FetchingChanged += Refresh;
        OnDetach(() => page.FetchingChanged -= Refresh);
    }

    protected override Node Render()
    {
        var button = new ArcButton
        {
            Variant = ButtonVariant.Ghost,
            Size = ControlSize.Medium,
            Class = "size-8 px-0",
            OnClick = _ => Page?.Refresh(),
            Rest = new AttributeDictionary { ["aria-label"] = Loc.T("common.refresh") },
            Children = [Ui.Icon(LucideIconKind.RefreshCw, 16, cls: Page?.IsFetching == true ? "animate-spin" : null)],
        };
        return button;
    }
}

/// <summary>The filters over the dashboard. The logo strip becomes a dropdown when the row has no room for it beside the token select and the range switch.</summary>
internal sealed partial class OverviewToolbar : View
{
    private double _width = double.PositiveInfinity;

    public OverviewPage? Page { get; set; }

    protected override void Attached()
    {
        if (Page is { } page) Watch(page, nameof(OverviewPage.Range), nameof(OverviewPage.ClientKind), nameof(OverviewPage.Token));
    }

    protected override Node Render()
    {
        if (Page is not { } page) return new Fragment();
        var clients = Use(page.Clients).Data;
        var tokens = Use(page.Tokens).Data ?? [];
        return new Div
        {
            Class = "mb-3 min-w-0",
            Children =
            [
                // Reports the row's width; 1px high and pulled out of the flow again.
                new DrawingSurface(_ => { }) { Style = "display:block;width:100%;height:1px;margin-bottom:-1px", OnContentBoxChanged = (box, _) => Measured(box.Width) },
                Ui.Split(
                    Ui.Row(8,
                        new ClientFilter
                        {
                            Clients = clients, Selected = page.ClientKind, Compact = _width < ClientFilter.RoomNeeded(clients, page.ClientKind),
                            Changed = kind => page.ClientKind = kind == "all" ? null : kind,
                        },
                        Ui.Choice([("", Loc.T("overview.allTokens")), .. tokens.Select(t => (t.Id, t.Name))], page.Token, v => page.Token = v, 176, Loc.T("overview.tokenFilter"))),
                    Ui.Segmented(StatsRange.Choices.Select(r => (r, Loc.T(StatsRange.LabelKey(r)))), page.Range, v => page.Range = v, Loc.T("overview.range"))),
            ],
        };
    }

    // Called while the frame is laid out: the rebuild waits for the next one.
    private void Measured(double width)
    {
        if (Math.Abs(width - _width) < 0.5) return;
        _width = width;
        UiThread.Post(Refresh);
    }
}

/// <summary>The usage trend: its title, the measure switch and the bars of the current filters.</summary>
internal sealed partial class TrendCard : View
{
    public OverviewPage? Page { get; set; }

    // Read from the page; given so that a change of either is a new build.
    public TrendMeasure Measure { get; set; }

    public string Range { get; set; } = StatsRange.Today;

    protected override Node Render()
    {
        if (Page is not { } page) return new Fragment();
        var q = Use(page.ByProvider());
        var period = Loc.T(StatsRange.LabelKey(Range));
        var measure = Measure;
        return Ui.Card(new Div
        {
            Class = "min-w-0 p-5",
            Children =
            [
                new Div
                {
                    Class = "mb-3 min-w-0",
                    Children =
                    [
                        Ui.Split(
                            Ui.Row(12,
                                Ui.Text(Loc.T("overview.usageTrend") + " · " + period, weight: Weight.Medium),
                                Ui.Row(6, new Div { Class = "size-2.5 shrink-0 rounded-[3px] bg-brand" }, Ui.Text(Loc.T(OverviewShaping.MeasureKey(measure)), 12, Ink.Secondary))),
                            Ui.Segmented(Measures.Select(m => (m.ToString(), Loc.T(OverviewShaping.MeasureKey(m)))), measure.ToString(), v => page.Measure = Measures.First(m => m.ToString() == v),
                                Loc.T("overview.measure"))),
                    ],
                },
                q.Data is { } series
                    ? ChartHeadline.Trend(OverviewShaping.Trend(series, measure, Range, page.Now), Loc.T(OverviewShaping.MeasureKey(measure)), period, Range == StatsRange.Today, 180,
                        v => OverviewShaping.FormatMeasure(v, measure))
                    : q.IsError ? Ui.ErrorState(q.Error?.Message) : Ui.Loading(4),
            ],
        });
    }

    private static readonly TrendMeasure[] Measures = [TrendMeasure.Requests, TrendMeasure.Tokens, TrendMeasure.CostUsd];
}
