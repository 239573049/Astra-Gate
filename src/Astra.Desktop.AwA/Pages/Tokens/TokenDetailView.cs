using System.Text.Json.Nodes;
using Astra.Api.Contracts;
using Astra.Desktop.Components.Tokens;
using Astra.Desktop.Core.Api;
using Astra.Desktop.Core.I18n;
using Astra.Desktop.Core.Overview;
using Astra.Desktop.Core.Tokens;
using Astra.Desktop.PluginUi;
using Astra.Desktop.Views;

namespace Astra.Desktop.Pages.Tokens;

/// <summary>
/// The token detail page's body (web <c>TokenDetailPage</c> markup): the range, five figures, the pool with live health, the trend, the breakdown by provider
/// and by model, and the latest requests. A token that cannot be loaded shows its error instead.
/// </summary>
public sealed partial class TokenDetailView : PageView<TokenDetailPage>
{
    private static string T(string key, params (string Name, object? Value)[] args) => Loc.T(key, args);

    private string RangeLabel => Loc.T(StatsRange.LabelKey(Page.Range));

    /// <inheritdoc />
    protected override Node? HeaderLeading() => Page.NeedsBack
        ? new Div { Class = "ml-2 shrink-0", Children = [Ui.IconButton(LucideIconKind.ArrowLeft, Loc.T("common.back"), Page.Back, variant: ButtonVariant.Secondary, size: ControlSize.Medium)] }
        : null;

    /// <inheritdoc />
    protected override Node? HeaderActions() => Page.Token.IsError || !Page.Token.HasData
        ? null
        : Ui.Button(Loc.T("tokens.detail.viewLogs"), Page.OpenLogs, icon: LucideIconKind.ScrollText, size: ControlSize.Medium);

    /// <inheritdoc />
    protected override Node Body()
    {
        var token = Use(Page.Token);
        Use(Page.Providers);   // names, read by the sections below
        if (token.IsError) return Ui.Alert(AlertTone.Danger, Loc.T("common.error"), token.Error?.Message ?? "");
        return new Div
        {
            Class = "mx-auto flex w-full min-w-0 max-w-[1100px] flex-col gap-4",
            Children =
            [
                new Div { Class = "flex justify-end", Children = [Ui.Segmented(StatsRange.Choices.Select(r => (r, Loc.T(StatsRange.LabelKey(r)))), Page.Range, r => Page.Range = r, Loc.T("overview.range"))] },
                new QueryHost<StatsSummaryDto>
                {
                    Query = Page.Summary(),
                    Content = q => q.Data is { } s ? Ui.Stats(OverviewShaping.TokenCards(s, RangeLabel, T), 5) : q.IsError ? Ui.Card(Ui.ErrorState(q.Error?.Message)) : Ui.Loading(3),
                },
                token.Data?.Pool is { } pool ? Pool(pool) : null,
                PluginShell.Slot("token.detail.sections", new JsonObject { ["tokenId"] = Page.Id }),
                new QueryHost<StatsSummaryDto>
                {
                    Query = Page.Summary(),
                    Content = q => q.Data is { Requests: 0 }
                        ? Ui.Card(Ui.Empty(Loc.T("overview.tokenEmpty.title", ("token", Page.Token.Data?.Name ?? "")), Loc.T("overview.tokenEmpty.detail", ("range", RangeLabel))))
                        : Ui.Stack(16, Trend(), ByProvider(), ByModel()),
                },
                Recent(),
            ],
        };
    }

    // Not clipped, else the card would hold back the tables' sticky heads.
    private static Node Card(params Node?[] children) => new Div { Class = Ui.CardClass, Style = "overflow:visible;padding:20px", Children = [.. children] };

    private static Node Heading(string text, string cls = "mb-3") => Ui.Text(text, weight: Weight.Medium, cls: cls);

    private static Node Section<TData>(Query<TData> query, int lines, Func<TData, Node> content) where TData : class => new QueryHost<TData>
    {
        Query = query,
        Content = q => q.Data is { } data ? content(data) : q.IsError ? Ui.ErrorState(q.Error?.Message) : Ui.Loading(lines),
    };

    /// <summary>The pool and each member's name with its live health (web "pool" section).</summary>
    private Node Pool(TokenPoolDto pool)
    {
        var members = TokenPresentation.PoolMembers(pool, Page.Providers.Data ?? [], Page.Clock, TimeSpan.FromMinutes(Page.Now.OffsetMinutes), Loc.Language, T);
        return Card(
            Heading(Loc.T("tokens.pool.title") + " · " + Loc.T(PoolStrategies.NameKey(pool.Strategy))),
            Ui.Wrap(20, 8,
            [
                .. members.Select(m => new Div
                {
                    Key = m.ProviderId,
                    Class = "flex min-w-0 flex-row items-center gap-2",
                    Children = [Ui.Dot(TokenViews.ToTone(m.Tone)), Ui.Text(m.Name), Ui.Text(m.HealthText, 12, Ink.Muted)],
                }),
            ]));
    }

    private Node Trend() => Card(
        Heading(Loc.T("overview.usageTrend") + " · " + RangeLabel),
        Section(Page.Series(), 4, series => ChartHeadline.Trend(OverviewShaping.RequestsTrend(series, Page.Range, Page.Now), Loc.T("overview.requests"), RangeLabel, Page.Range == StatsRange.Today, 160,
            v => StatsFormat.Tokens((decimal)v))));

    private Node ByProvider() => Card(
        Heading(Loc.T("tokens.detail.byProvider"), "mb-1"),
        Ui.Note(Loc.T("tokens.detail.byProviderHint"), cls: "mb-3"),
        Section(Page.ByProvider(), 3, stats => Ui.Table(Loc.T("tokens.detail.byProvider"), TokenPresentation.ProviderRows(stats, Page.Providers.Data ?? []), r => r.Id,
        [
            new(Loc.T("tokens.detail.provider"), "name", r => r.Name),
            new(Loc.T("overview.requests"), "requests", r => r.Requests, r => StatsFormat.Tokens(r.Requests), Numeric: true),
            new(Loc.T("tokens.detail.share"), "share", r => r.Share, r => StatsFormat.Percent(r.Share), Numeric: true),
            // A provider with no requests has no success rate to show.
            new(Loc.T("overview.successRate"), "success", r => r.Success, r => r.Requests > 0 ? StatsFormat.Percent(r.Success) : StatsFormat.Dash, Numeric: true),
            new(Loc.T("overview.avgTtft"), "ttft", r => r.Ttft, r => StatsFormat.Ms(r.Ttft), Numeric: true),
            new(Loc.T("overview.cost"), "cost", r => r.Cost, r => StatsFormat.Usd(r.Cost), Numeric: true),
            new(Loc.T("tokens.detail.failoversOut"), "out", r => r.Out, Numeric: true),
            new(Loc.T("tokens.detail.failoversIn"), "in", r => r.In, Numeric: true),
        ], Loc.T("common.noData"), cls: "sticky-table")));

    private Node ByModel() => Card(
        Heading(Loc.T("tokens.detail.byModel")),
        Section(Page.Models(), 3, models => Ui.Table(Loc.T("tokens.detail.byModel"), TokenPresentation.ModelRows(models), r => r.Model,
        [
            new(Loc.T("tokens.detail.model"), "model", r => r.Model),
            new(Loc.T("overview.requests"), "requests", r => r.Requests, r => StatsFormat.Tokens(r.Requests), Numeric: true),
            new(Loc.T("overview.tokens"), "tokens", r => r.Tokens, r => StatsFormat.Tokens(r.Tokens, true), Numeric: true),
            new(Loc.T("overview.cost"), "cost", r => r.Cost, r => StatsFormat.Usd(r.Cost), Numeric: true),
        ], Loc.T("common.noData"), cls: "sticky-table")));

    private Node Recent()
    {
        var zone = TimeSpan.FromMinutes(Page.Now.OffsetMinutes);
        return Card(
            new Div { Class = "mb-3", Children = [Ui.Split(Heading(Loc.T("tokens.detail.recent"), ""), Ui.Link(Loc.T("tokens.detail.viewLogs"), Page.OpenLogs))] },
            Section(Page.Recent(), 3, page => Ui.Table(Loc.T("tokens.detail.recent"), TokenPresentation.LogRows(page.Items), r => r.Id,
            [
                new(Loc.T("tokens.detail.time"), "time", r => r.Time, r => StatsFormat.Time(r.Time, Page.Clock, zone, Loc.Language), Sortable: false),
                // The model's name opens the request in the log.
                new(Loc.T("tokens.detail.model"), "model", r => r.Model, Cell: r => Ui.Pressable(Ui.Text(r.Model), () => Page.OpenRequest(r.Id), "min-w-0 rounded-[4px]", Loc.T("requests.openDetail", ("model", r.Model))), Sortable: false),
                new(Loc.T("tokens.detail.provider"), "provider", r => r.Provider, Sortable: false),
                new(Loc.T("tokens.detail.status"), "status", r => r.Status, Cell: r => Ui.Badge(Loc.T("status." + r.Status), r.Status == "success" ? Tone.Green : Tone.Red), Sortable: false),
                new(Loc.T("overview.cost"), "cost", r => r.Cost, r => StatsFormat.Usd(r.Cost), Numeric: true, Sortable: false),
            ], Loc.T("common.noData"), cls: "sticky-table")));
    }
}
