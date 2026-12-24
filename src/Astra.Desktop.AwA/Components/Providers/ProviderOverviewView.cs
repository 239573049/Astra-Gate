using System.Globalization;
using Astra.Api.Contracts;
using Astra.Desktop.Core.I18n;
using Astra.Desktop.Core.Overview;
using Astra.Desktop.Core.Providers;

namespace Astra.Desktop.Components.Providers;

/// <summary>
/// Colors of the provider charts (web <c>SHARE_COLORS</c> in components/ProviderOverview.tsx: accent, success, warning, then three fixed
/// hues; "other" is the muted text color) and of a success rate (web <c>successColor</c>).
/// </summary>
internal static class ProviderPalette
{
    /// <summary>The fill class of series slot <paramref name="index"/> (-1: "other").</summary>
    public static string Fill(int index) => index switch
    {
        0 => "bg-accent",
        1 => "bg-success",
        2 => "bg-warning",
        3 => "bg-[#af52de]",
        4 => "bg-[#5ac8fa]",
        5 => "bg-[#ff2d55]",
        _ => "bg-muted",
    };

    /// <summary>The same color as a CSS value.</summary>
    public static string Css(int index) => index switch
    {
        0 => "var(--arc-accent)",
        1 => "var(--arc-success)",
        2 => "var(--arc-warning)",
        3 => "#af52de",
        4 => "#5ac8fa",
        5 => "#ff2d55",
        _ => "var(--arc-text-muted)",
    };

    /// <summary>Green from 97 %, orange from the low-success line, red below it.</summary>
    public static Ink Success(double rate) => rate >= 0.97 ? Ink.Success : rate >= ProviderHealthRules.LowSuccessRate ? Ink.Warning : Ink.Danger;

    /// <summary>The dot tone of a health state (web <c>HEALTH_TONE</c>).</summary>
    public static Tone Tone(ProviderHealth health) => health switch
    {
        ProviderHealth.Healthy => Kit.Tone.Green,
        ProviderHealth.NoKey => Kit.Tone.Orange,
        ProviderHealth.LowSuccess => Kit.Tone.Red,
        ProviderHealth.Disabled => Kit.Tone.Neutral,
        _ => throw new ArgumentOutOfRangeException(nameof(health)),
    };
}

/// <summary>
/// Seven days of requests as small bars (web <c>MiniBars</c>): 6 px bars 2 px apart, 22 px tall, the height a square root of the maximum
/// every card and row shares (<see cref="MiniBarScale"/>); a day without requests is a 2 px stub in the border color.
/// </summary>
internal static class MiniBars
{
    private const double Tall = 22;

    public static Node Create(IReadOnlyList<int> values, long max, IReadOnlyList<string> labels) => new Tooltip
    {
        Content = string.Join('\n', values.Select((v, i) => $"{(i < labels.Count ? labels[i] : "")}: {v}")),
        DelayMs = 400,
        Class = "whitespace-pre-line",
        Children =
        [
            new Div
            {
                Class = "flex h-[22px] shrink-0 flex-row items-end gap-0.5",
                Children =
                [
                    .. values.Select((v, i) =>
                    {
                        var share = MiniBarScale.Share(v, max);
                        return new Div
                        {
                            Key = i.ToString(CultureInfo.InvariantCulture),
                            Class = share > 0 ? "w-1.5 rounded-t-[2px] bg-accent" : "h-0.5 w-1.5 bg-border",
                            Style = share > 0 ? $"height:{KitStyle.Px(share * Tall)}" : null,
                        };
                    }),
                ],
            },
        ],
    };
}

/// <summary>
/// The summary above the provider list (web <c>ProviderOverview</c>): four figures over the page's range, the request share bar with its
/// legend, and — while the charts are open — the ranking, the cost share and the health tiles.
/// </summary>
internal static class ProviderOverviewView
{
    public static Node Create(ProviderOverviewData d, string range, bool chartsOpen)
    {
        var rangeLabel = Loc.T("range." + range);
        var summary = Ui.Card(Ui.Pad(Ui.Stack(0,
            new Div
            {
                Class = "grid grid-cols-[repeat(auto-fill,minmax(160px,1fr))] gap-3",
                Children =
                [
                    Figure(Loc.T("providers.overview.requests"), ProviderFormat.FormatTokens(d.Requests, true), rangeLabel),
                    Figure(Loc.T("providers.overview.cost"), ProviderFormat.FormatUsd(d.CostUsd), rangeLabel),
                    Figure(Loc.T("providers.overview.successRate"), d.SuccessRate is { } rate ? StatsFormat.Percent(rate) : "—",
                        d.Failovers > 0 ? Loc.T("providers.overview.failoverCount", ("count", d.Failovers)) : rangeLabel, d.SuccessRate is { } r ? ProviderPalette.Success(r) : Ink.Foreground),
                    Figure(Loc.T("providers.overview.enabled"), $"{d.Enabled} / {d.Total}", Loc.T("providers.overview.withTraffic", ("count", d.WithTraffic))),
                ],
            },
            chartsOpen && d.RequestShare.Count > 0 ? ShareBar(d.RequestShare, d.Requests) : null,
            chartsOpen && d.RequestShare.Count > 0 ? Legend(d.RequestShare, d.Requests, column: false) : null)));
        return new Div
        {
            Class = "mb-3 flex min-w-0 flex-col gap-3",
            Children =
            [
                summary,
                chartsOpen
                    ? new Div
                    {
                        Class = "grid grid-cols-[repeat(auto-fill,minmax(280px,1fr))] gap-3",
                        Children =
                        [
                            Chart(Loc.T("providers.overview.ranking"), rangeLabel, Ranking(d.RequestShare)),
                            Chart(Loc.T("providers.overview.costShare"), ProviderFormat.FormatUsd(d.CostUsd), CostShare(d)),
                            Chart(Loc.T("providers.overview.health"), Loc.T("range.7d"), Health(d.Health)),
                        ],
                    }
                    : null,
            ],
        };
    }

    private static Node Figure(string label, string value, string hint, Ink ink = Ink.Foreground) => Ui.Stack(0,
        Ui.Text(label, 11, Ink.Muted, cls: "leading-[15px]"),
        Ui.Text(value, 19, ink, Weight.SemiBold, cls: "leading-6 tabular-nums"),
        Ui.Text(hint, 11, Ink.Muted, cls: "leading-[15px]"));

    private static Node ShareBar(IReadOnlyList<ShareSlice> slices, long total) => new Div
    {
        Class = "mt-3 flex h-2.5 flex-row overflow-hidden rounded-pill bg-border",
        Children =
        [
            .. slices.Select(s => new Div
            {
                Key = s.Key,
                Class = "flex min-w-0 [&>*]:h-full [&>*]:w-full",
                Style = $"flex:{s.Value.ToString("0.####", CultureInfo.InvariantCulture)} 1 0px",
                Children = [Ui.Tip($"{s.Name}: {s.Value:0} ({StatsFormat.Percent(s.Value / total)})", new Div { Class = Ui.Join("h-full w-full", ProviderPalette.Fill(s.ColorIndex)) })],
            }),
        ],
    };

    private static Node Legend(IReadOnlyList<ShareSlice> slices, double total, bool column) => new Div
    {
        Class = column ? "flex min-w-0 flex-col justify-center gap-1" : "mt-2 flex min-w-0 flex-row flex-wrap gap-x-3.5 gap-y-1 py-0.5",
        Children =
        [
            .. slices.Select(s => new Div
            {
                Key = s.Key,
                Class = "flex min-w-0 flex-row items-center gap-1.5",
                Children =
                [
                    new Div { Class = Ui.Join("size-2 shrink-0 rounded-[2px]", ProviderPalette.Fill(s.ColorIndex)) },
                    ProviderUi.Trimmed(s.Name, Ui.Text(s.Name, 11, Ink.Secondary), column ? "max-w-[120px]" : "max-w-[200px]"),
                    Ui.Text(StatsFormat.Percent(total > 0 ? s.Value / total : 0), 11, Ink.Muted, cls: "shrink-0 tabular-nums"),
                ],
            }),
        ],
    };

    private static Node Chart(string title, string hint, Node body)
        => Ui.Card(Ui.Pad(Ui.Stack(10, Ui.Split(Ui.Text(title, 12, Ink.Secondary, Weight.Medium), Ui.Text(hint, 12, Ink.Muted)), body)), cls: "min-h-[164px]");

    private static Node Empty(string text) => new Div { Class = "flex h-[110px] items-center justify-center", Children = [Ui.Text(text, 12, Ink.Muted)] };

    private static Node Ranking(IReadOnlyList<ShareSlice> share)
    {
        var top = share.Where(s => s.Key != ProviderOverviewData.OtherKey).ToList();
        return top.Count == 0 ? Empty(Loc.T("providers.overview.noData")) : new Div
        {
            Class = "flex min-w-0 flex-col gap-1.5",
            Children =
            [
                .. top.Select(s => new Div
                {
                    Key = s.Key,
                    Class = "grid grid-cols-[96px_minmax(0,1fr)_44px] items-center gap-2",
                    Children =
                    [
                        ProviderUi.Trimmed(s.Name, Ui.Text(s.Name, 12)),
                        new Div
                        {
                            Class = "h-2 overflow-hidden rounded-pill bg-border",
                            Children = [new Div { Class = Ui.Join("h-full rounded-pill", ProviderPalette.Fill(s.ColorIndex)), Style = Percent(s.Value / top[0].Value) }],
                        },
                        Ui.Text(ProviderFormat.FormatTokens((long)s.Value, true), 12, Ink.Secondary, cls: "text-right tabular-nums"),
                    ],
                }),
            ],
        };
    }

    // web Donut: a 104 px ring of 17 px, a conic gradient from 12 o'clock clockwise.
    private static Node CostShare(ProviderOverviewData d)
    {
        if (d.CostShare.Count == 0) return Empty(Loc.T("providers.overview.noCost"));
        var total = (double)d.CostUsd;
        var stops = new List<string>();
        double at = 0;
        foreach (var s in d.CostShare)
        {
            var end = Math.Min(360, at + (total > 0 ? s.Value / total * 360 : 0));
            stops.Add(string.Create(CultureInfo.InvariantCulture, $"{ProviderPalette.Css(s.ColorIndex)} {at:0.##}deg {end:0.##}deg"));
            at = end;
        }
        return Ui.Row(16,
            new Div
            {
                Class = "flex size-[104px] shrink-0 items-center justify-center rounded-full",
                Style = $"background:conic-gradient({string.Join(", ", stops)})",
                Children = [new Div { Class = "flex size-[70px] items-center justify-center rounded-full bg-surface", Children = [Ui.Text(ProviderFormat.FormatUsd(d.CostUsd), 12, weight: Weight.SemiBold)] }],
            },
            Legend(d.CostShare, total, column: true));
    }

    private static Node Health(IReadOnlyDictionary<ProviderHealth, int> counts) => new Div
    {
        Class = "grid grid-cols-2 gap-2",
        Children =
        [
            Tile(ProviderHealth.Healthy, Loc.T("providers.overview.healthy"), counts.GetValueOrDefault(ProviderHealth.Healthy)),
            Tile(ProviderHealth.LowSuccess, Loc.T("providers.overview.lowSuccess"), counts.GetValueOrDefault(ProviderHealth.LowSuccess)),
            Tile(ProviderHealth.NoKey, Loc.T("providers.noKey"), counts.GetValueOrDefault(ProviderHealth.NoKey)),
            Tile(ProviderHealth.Disabled, Loc.T("providers.card.disabled"), counts.GetValueOrDefault(ProviderHealth.Disabled)),
        ],
    };

    private static string Percent(double share) => string.Create(CultureInfo.InvariantCulture, $"width:{share * 100:0.##}%");

    private static Node Tile(ProviderHealth state, string label, int count) => new Div
    {
        Class = "min-w-0 rounded-[8px] bg-surface-muted px-2.5 py-2",
        Children =
        [
            Ui.Text(count.ToString(CultureInfo.InvariantCulture), 18, weight: Weight.SemiBold, cls: "leading-[22px] tabular-nums"),
            Ui.Row(6, Ui.Dot(ProviderPalette.Tone(state)), Ui.Text(label, 11, Ink.Muted)),
        ],
    };
}

/// <summary>One row of the providers table (web <c>ProviderRow</c>): the sort values and what the cells draw.</summary>
internal sealed record ProviderTableRow(
    ProviderDto Provider, ProviderStatDto? Stat, ProviderHealth Health, int[] Days, long Requests, double SuccessRate, double Ttft, long Tokens, decimal Cost)
{
    public static ProviderTableRow From(ProviderDto p, ProviderStatDto? s, int[] days) => new(
        p, s, ProviderHealthRules.Of(p, s), days, days.Sum(d => (long)d),
        s is { Requests: > 0 } ? s.SuccessRate : -1, s?.AvgTtftMs ?? -1, s is null ? 0 : s.InputTokens + s.OutputTokens, s?.CostUsd ?? 0);
}

/// <summary>
/// The table view (web <c>ProvidersTable</c>): one sortable row per provider over the cards' week, most requests first. The name cell opens
/// the provider; the last cell is the enabled switch.
/// </summary>
internal static class ProvidersTableView
{
    public static Node Create(IReadOnlyList<ProviderTableRow> rows, long max, IReadOnlyList<string> labels, ProviderCardServices services)
    {
        List<Column<ProviderTableRow>> columns =
        [
            new(Loc.T("providers.col.provider"), "name", r => r.Provider.Name, Cell: r => NameCell(r, services)),
            new(Loc.T("providers.col.status"), "health", r => ProviderHealthRules.SortOrder(r.Health),
                Cell: r => Ui.Row(6, Ui.Dot(ProviderPalette.Tone(r.Health)), Ui.Text(Loc.T(ProviderHealthRules.LabelKey(r.Health)), 12, Ink.Secondary)), Width: "112px"),
            new(Loc.T("providers.col.models"), "models", r => r.Provider.ModelCount, Width: "72px", Numeric: true),
            new(Loc.T("providers.col.trend"), "days", r => r.Requests, Cell: r => MiniBars.Create(r.Days, max, labels), Width: "84px", Sortable: false),
            new(Loc.T("providers.col.requests"), "requests", r => r.Requests, r => r.Requests > 0 ? ProviderFormat.FormatTokens(r.Requests, true) : "—", Width: "84px", Numeric: true),
            new(Loc.T("providers.col.successRate"), "successRate", r => r.SuccessRate, Cell: SuccessCell, Width: "124px"),
            new(Loc.T("providers.col.ttft"), "ttft", r => r.Ttft, r => r.Ttft >= 0 ? StatsFormat.Ms(r.Ttft) : "—", Width: "96px", Numeric: true),
            new(Loc.T("providers.col.tokens"), "tokens", r => r.Tokens, r => r.Stat is { } s && r.Tokens > 0
                ? $"{ProviderFormat.FormatTokens(s.InputTokens, true)} / {ProviderFormat.FormatTokens(s.OutputTokens, true)}"
                : "—", Width: "128px", Numeric: true),
            new(Loc.T("providers.col.cost"), "cost", r => r.Cost, r => r.Cost > 0 ? ProviderFormat.FormatUsd(r.Cost) : "—", Width: "96px", Numeric: true),
            new(Loc.T("providers.col.enabled"), "enabled", r => r.Provider.Enabled ? 1 : 0, Cell: r => new ProviderEnabledSwitch { Provider = r.Provider, Services = services }, Width: "76px"),
        ];
        if (services.Selecting)
            columns.Insert(0, new("", "select", r => r.Provider.Id, Cell: r => ProviderUi.Tick(services.IsSelected(r.Provider.Id), _ => services.ToggleSelect(r.Provider.Id), r.Provider.Name), Width: "44px", Sortable: false));
        return Ui.Table(Loc.T("nav.providers"), rows, r => r.Provider.Id, columns, Loc.T("providers.empty"), "requests", descending: true);
    }

    private static Node NameCell(ProviderTableRow r, ProviderCardServices services)
    {
        var p = r.Provider;
        return Ui.Pressable(
            Ui.Row(8,
                new Div { Class = p.Enabled ? "shrink-0" : "shrink-0 opacity-50", Children = [BrandIcon.Provider(p.Name, p.Icon, 22)] },
                Ui.Stack(0,
                    Ui.Text(p.Name, 13, p.Enabled ? Ink.Foreground : Ink.Muted, Weight.Medium, cls: "group-hover:text-accent"),
                    Ui.Text(ProviderFormat.HostOf(p.Endpoints.FirstOrDefault()?.BaseUrl) ?? "—", 11, Ink.Muted, mono: true))),
            () => services.Press(p), "group rounded-control", p.Name);
    }

    private static Node SuccessCell(ProviderTableRow r) => r.SuccessRate < 0
        ? Ui.Text("—", 13, Ink.Muted)
        : Ui.Row(6,
            new Div
            {
                Class = "h-[5px] w-10 shrink-0 overflow-hidden rounded-pill bg-border",
                Children = [new Div { Class = Ui.Join("h-full", SuccessFill(ProviderPalette.Success(r.SuccessRate))), Style = $"width:{KitStyle.Px(40 * r.SuccessRate)}" }],
            },
            Ui.Text(StatsFormat.Percent(r.SuccessRate), 12, cls: "tabular-nums"));

    private static string SuccessFill(Ink ink) => ink == Ink.Success ? "bg-success" : ink == Ink.Warning ? "bg-warning" : "bg-danger";
}
