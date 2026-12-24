using System.Globalization;
using System.Text.Json.Nodes;
using Astra.Api.Contracts;
using Astra.Core.Privacy;
using Astra.Core.Routing;
using Astra.Desktop.Core.I18n;
using Astra.Desktop.Core.Requests;
using Astra.Desktop.Core.Traces;
using Astra.Desktop.PluginUi;
using Astra.Desktop.Shell;
using Tone = Astra.Desktop.Components.Kit.Tone;

namespace Astra.Desktop.Components.Requests;

/// <summary>
/// The request detail dialog (web <c>RequestDetailSheet</c>): summary, timing, token usage, the context window, the error, the smart-routing decision, the
/// privacy outcome, the per-token-type bill and the raw usage / pricing / captured bodies. It follows its query while it is open (an in-flight request
/// refetches every second). Open it with <see cref="Overlays.ShowAsync(Func{Node})"/>.
/// </summary>
public sealed partial class RequestDetailSheet : View
{
    private RequestDetailViewModel? _own;

    /// <summary>The page's context.</summary>
    public PageContext Context { get; set; } = null!;

    /// <summary>The request.</summary>
    public string Id { get; set; } = "";

    /// <summary>The page's own view model of the request (the request log keeps one); without it the sheet makes one and disposes it.</summary>
    public RequestDetailViewModel? Detail { get; set; }

    /// <summary>The zone times are shown in; null = the machine's.</summary>
    public TimeZoneInfo? TimeZone { get; set; }

    /// <summary>Told how to close the sheet once it is up, for a page that closes it itself.</summary>
    public Action<Action>? Shown { get; set; }

    private static TraceText T => TraceTexts.FromLoc;

    private RequestDetailViewModel Model => Detail ?? (_own ??= new RequestDetailViewModel(Context, Id));

    /// <inheritdoc />
    protected override void Attached()
    {
        base.Attached();
        Watch(Model.Detail);
        Shown?.Invoke(() => CloseSheet());
    }

    /// <inheritdoc />
    protected override void Detached()
    {
        base.Detached();
        _own?.Dispose();
        _own = null;
    }

    /// <inheritdoc />
    protected override Node Render()
    {
        var q = Model.Detail;
        var r = q.HasData ? q.Data : null;
        return new Sheet
        {
            Title = RequestPresentation.DetailTitle(r?.RequestedModel, T),
            Description = r?.Id,
            Width = 780,
            Body = new Div
            {
                // Takes the dialog's first focus (the arrow keys scroll it) instead of a control far down, which would scroll the summary away.
                TabIndex = 0,
                Class = "flex min-w-0 flex-col gap-6 outline-none",
                Children =
                [
                    q.IsLoading || (!q.HasData && !q.IsError) ? Ui.Loading(5) : null,
                    q.IsError ? Ui.Alert(AlertTone.Danger, Loc.T("common.error"), q.Error?.Message) : null,
                    .. r is null ? [] : Sections(r),
                ],
            },
            Footer =
            [
                Ui.Button(Loc.T("traces.openTrace"), OpenTrace, ButtonVariant.Ghost, size: ControlSize.Medium, cls: "text-accent hover:text-accent"),
                Ui.Button(Loc.T("common.close"), () => CloseSheet(true), size: ControlSize.Medium),
            ],
        };
    }

    // "查看链路": the request's span tree in the traces page (web /traces/requests/:id).
    private void OpenTrace()
    {
        CloseSheet(true);
        Context.Navigator.Push(nameof(AppRoute.Traces), TraceRoutes.Request(Id).Path);
    }

    private IEnumerable<Node?> Sections(RequestDetailDto r)
    {
        yield return new Div { Class = "grid grid-cols-2 items-start gap-8", Children = [Summary(r), Timing(r)] };
        yield return RequestDetailParts.Usage(UsageSplit.Of(r));
        yield return RequestDetailParts.ContextWindow(r.Context);
        if (!string.IsNullOrEmpty(r.ErrorType) || !string.IsNullOrEmpty(r.ErrorMessage))
            yield return Ui.Alert(AlertTone.Danger, r.ErrorType ?? Loc.T("requests.detail.error"), content: string.IsNullOrEmpty(r.ErrorMessage) ? null : Ui.Selectable(r.ErrorMessage, 12, Ink.Secondary));
        if (r.Routing is { } routing) yield return Routing(routing);
        if (r.Privacy is { } privacy) yield return Privacy(privacy);
        yield return Billing(r);
        yield return Raw(r);
        var id = r.Id;
        yield return PluginShell.Menu("request.row", () => new JsonObject { ["requestId"] = id }) is { } menu ? new Div { Class = "flex", Children = [menu] } : null;
        yield return PluginShell.Slot("request.detail.sections", new JsonObject { ["requestId"] = id });
    }

    private Node Summary(RequestDetailDto r) => Ui.DetailSection(Loc.T("requests.detail.summary"), Rows(
        Ui.KeyValue(Loc.T("requests.col.time"), RequestFormat.DateTime(r.StartedAtUtc, Loc.Language, TimeZone)),
        Ui.KeyValue(Loc.T("requests.col.client"), RequestPresentation.RequestClientName(r.ClientKind, r.TokenId, T)),
        Ui.KeyValue(Loc.T("requests.col.token"), r.TokenName ?? TraceFormat.Dash),
        Ui.KeyValue(Loc.T("requests.col.origin"), RequestPresentation.Origin(r.Remote, r.ClientIp, T)),
        Ui.KeyValue(Loc.T("requests.col.provider"), r.ProviderName ?? TraceFormat.Dash),
        string.IsNullOrEmpty(r.AccountId) ? null : Ui.KeyValue(Loc.T("requests.detail.account"), r.AccountName ?? r.AccountId),
        Ui.KeyValue(Loc.T("requests.detail.protocol"), RequestBadges.Protocol(r.InboundProtocol, r.UpstreamProtocol, r.Passthrough, large: true)),
        Ui.KeyValue(Loc.T("requests.detail.requestedModel"), r.RequestedModel ?? TraceFormat.Dash),
        Ui.KeyValue(Loc.T("requests.detail.upstreamModel"), r.UpstreamModel ?? TraceFormat.Dash),
        Ui.KeyValue(Loc.T("requests.detail.responseModel"), RequestBadges.ResponseModel(r.RequestedModel, r.UpstreamModel, r.ResponseModel, r.Status, labeled: false, large: true)),
        Ui.KeyValue(Loc.T("requests.detail.systemModel"), r.SystemModelId ?? TraceFormat.Dash),
        Ui.KeyValue(Loc.T("requests.detail.reasoning"), RequestBadges.ReasoningValue(r.ReasoningEffort, r.ReasoningMode, r.ReasoningBudgetTokens)),
        Ui.KeyValue(Loc.T("requests.detail.stream"), r.Stream ? Loc.T("common.yes") : Loc.T("common.no")),
        string.IsNullOrEmpty(r.ServiceTier) ? null : Ui.KeyValue("service_tier", r.ServiceTier),
        string.IsNullOrEmpty(r.UpstreamRequestId) ? null : Ui.KeyValue(Loc.T("requests.detail.upstreamId"), r.UpstreamRequestId, mono: true)),
        RequestBadges.Status(r.Status, r.HttpStatus));

    private static Node Timing(RequestDetailDto r) => Ui.DetailSection(Loc.T("requests.detail.timing"), Rows(
        Ui.KeyValue("TTFB", TraceFormat.Ms(r.TtfbMs)),
        Ui.KeyValue("TTFT", TraceFormat.Ms(r.TtftMs)),
        Ui.KeyValue(Loc.T("requests.detail.generation"), TraceFormat.Ms(r.GenerationMs)),
        Ui.KeyValue(Loc.T("requests.detail.total"), TraceFormat.Ms(r.TotalMs)),
        Ui.KeyValue(Loc.T("requests.detail.tps"), RequestFormat.Tps(r.OutputTps)),
        Ui.KeyValue(Loc.T("requests.col.tokens"), $"{TraceFormat.Tokens(r.TotalInputTokens)} / {TraceFormat.Tokens(r.TotalOutputTokens)}")));

    private static Node Rows(params Node?[] rows) => new Div { Class = "flex min-w-0 flex-col", Children = [.. rows] };

    private static Node Routing(RoutingReport routing) => Ui.DetailSection(Loc.T("traces.node.routing"), Rows(
        Ui.KeyValue(Loc.T("requests.routing.grade"), $"{routing.Grade} · {routing.Model}"),
        Ui.KeyValue(Loc.T("traces.kv.routeSource"), RequestPresentation.RouteSource(routing.Source, T)),
        Ui.KeyValue(Loc.T("traces.kv.routeMode"), RequestPresentation.RouteMode(routing.Mode, T)),
        routing.Confidence is { } c ? Ui.KeyValue(Loc.T("traces.kv.routeConfidence"), TraceFormat.Percent(c)) : null,
        string.IsNullOrEmpty(routing.Reason) ? null : Ui.KeyValue(Loc.T("requests.routing.reason"), RequestPresentation.GroupReason(routing.Reason, T)),
        string.IsNullOrEmpty(routing.FallbackReason) ? null : Ui.KeyValue(Loc.T("traces.kv.routeFallback"), RequestPresentation.RouteReason(routing.FallbackReason, T)),
        string.IsNullOrEmpty(routing.AdjustedFrom) ? null : Ui.KeyValue(Loc.T("traces.kv.routeAdjusted"), $"{routing.AdjustedFrom} · {RequestPresentation.Unusable(routing.AdjustedReason, T)}"),
        routing.JudgeMs is { } ms ? Ui.KeyValue(Loc.T("requests.routing.judgeMs"), TraceFormat.Ms(ms)) : null),
        RequestBadges.Routing(routing));

    private static Node Privacy(PrivacyReport privacy)
    {
        var badge = privacy.Blocked ? Ui.Badge(Loc.T("requests.detail.privacyBlocked"), Tone.Red)
            : privacy.DryRun ? Ui.Badge(Loc.T("requests.detail.privacyDryRun"))
            : Ui.Badge(Loc.T("requests.detail.privacyRedacted", ("count", privacy.Redactions)), Tone.Orange);
        if (privacy.Hits.Count == 0) return Ui.DetailSection(Loc.T("requests.detail.privacy"), Ui.Note(Loc.T("settings.privacy.noHits"), Ink.Secondary), badge);
        return Ui.DetailSection(Loc.T("requests.detail.privacy"), Ui.Stack(4,
        [
            .. privacy.Hits.Select(h => Ui.Wrap(8, 4,
                Ui.Badge(RequestPresentation.PrivacyActionKey(h.Action) is { } action ? Loc.T(action) : h.Action, h.Action switch { "block" => Tone.Red, "redact" => Tone.Orange, _ => Tone.Neutral }),
                Ui.Text($"{(RequestPresentation.PrivacyCategoryKey(h.Category) is { } category ? Loc.T(category) : h.Category)} · {h.RuleId} × {h.Count}", 12),
                h.Samples is { Count: > 0 } samples ? Ui.Selectable(string.Join("  ", samples), 11, Ink.Muted, mono: true) : null)),
        ]), badge);
    }

    private static Node Billing(RequestDetailDto r)
    {
        var (tone, text) = RequestPresentation.PricingSource(r.PricingSource ?? "none", r.PriceKey, T);
        return Ui.DetailSection(Loc.T("requests.detail.billing"), Ui.Stack(12,
            Ui.Selectable(TraceFormat.Nanos(r.CostNanoUsd), 22, cls: "font-medium tabular-nums"),
            r.UsageSource == "missing" ? Ui.Alert(AlertTone.Warning, Loc.T("requests.detail.usageMissing")) : null,
            r.UsageItems.Count > 0 ? UsageTable(r.UsageItems) : null,
            string.IsNullOrEmpty(r.BillingDescription) ? null : Ui.Selectable(r.BillingDescription, 12, Ink.Secondary, cls: "leading-[19.5px]")), Ui.Badge(text, tone));
    }

    /// <summary>The per-token-type bill (web <c>usageColumns</c> over <c>SortableDataTable</c>).</summary>
    private static Node UsageTable(IReadOnlyList<UsageItemDto> items) => Ui.Table(
        Loc.T("requests.detail.billing"),
        items.Select((item, index) => (Item: item, Index: index)),
        row => row.Index.ToString(CultureInfo.InvariantCulture),
        [
            new(Loc.T("billing.type"), "type", row => row.Item.TokenType, Cell: row => TokenType(row.Item)),
            new(Loc.T("billing.tokens"), "tokens", row => row.Item.Tokens, row => row.Item.IsPerCall ? $"{row.Item.Tokens}×" : TraceFormat.Tokens(row.Item.Tokens), Numeric: true),
            new(Loc.T("billing.unitPrice"), "unitPrice", row => double.TryParse(row.Item.UnitPrice, NumberStyles.Float, CultureInfo.InvariantCulture, out var price) ? price : 0,
                row => RequestFormat.UnitPrice(row.Item.UnitPrice) + (row.Item.Multipliers is { Count: > 0 } m ? $" ({string.Join(", ", m)})" : ""), Numeric: true),
            new(Loc.T("billing.tier"), "tier", row => row.Item.TierApplied),
            new(Loc.T("billing.cost"), "cost", row => row.Item.CostNanoUsd, row => TraceFormat.Nanos(row.Item.CostNanoUsd), Numeric: true),
        ]);

    /// <summary>A billed token type: its label over the raw type, tinted for cache reads / writes, with "→ priced as" when billed as another (web <c>TokenTypeLabel</c>).</summary>
    private static Node TokenType(UsageItemDto item)
    {
        var label = RequestPresentation.TokenTypeLabel(item.TokenType, T);
        var ink = item.TokenType == "cache_read" ? Ink.Success : item.TokenType.StartsWith("cache_write_", StringComparison.Ordinal) ? Ink.Warning : Ink.Foreground;
        return Ui.Stack(0,
            Ui.Text(label ?? item.TokenType, 13, ink),
            label is null ? null : Ui.Text(string.IsNullOrEmpty(item.PricedAs) || item.PricedAs == item.TokenType ? item.TokenType : $"{item.TokenType} → {item.PricedAs}", 10.5, Ink.Muted, mono: true));
    }

    /// <summary>Raw usage, the price snapshot, then each captured body that exists; one open at a time (web <c>raw</c>).</summary>
    private Node? Raw(RequestDetailDto r)
    {
        var items = new List<(string Title, Func<Node> Content)>();
        if (r.UsageRaw is { } usage) items.Add((Loc.T("requests.detail.usageRaw"), () => new CodePanel { Code = RequestFormat.Pretty(usage) }));
        if (r.PricingSnapshot is { } pricing) items.Add((Loc.T("requests.detail.pricingSnapshot"), () => new CodePanel { Code = RequestFormat.Pretty(pricing) }));
        if (r.Bodies is { } bodies)
        {
            string?[] previews = [bodies.ClientRequest, bodies.UpstreamRequest, bodies.UpstreamRequestHeaders, bodies.UpstreamResponse, bodies.ClientResponse];
            long?[] sizes = [bodies.Sizes?.ClientRequest, bodies.Sizes?.UpstreamRequest, bodies.Sizes?.UpstreamRequestHeaders, bodies.Sizes?.UpstreamResponse, bodies.Sizes?.ClientResponse];
            for (var i = 0; i < RequestPaths.BodyParts.Count; i++)
            {
                if (previews[i] is not { Length: > 0 } preview) continue;
                var (key, part) = RequestPaths.BodyParts[i];
                var size = sizes[i];
                items.Add((Loc.T("requests.body." + key), () => new RequestBodyPanel { Body = Model.Body(key, part), Preview = preview, Size = size, Limit = bodies.PreviewLimit }));
            }
        }
        if (items.Count == 0) return null;
        var open = Math.Min(Model.ExpandedRawIndex, items.Count - 1);
        return new Accordion
        {
            Value = open < 0 ? "" : open.ToString(CultureInfo.InvariantCulture),
            ValueChanged = value =>
            {
                Model.ExpandedRawIndex = int.TryParse(value, CultureInfo.InvariantCulture, out var index) ? index : -1;
                Refresh();
            },
            Children =
            [
                .. items.Select((item, index) => new AccordionItem
                {
                    Key = item.Title,
                    Value = index.ToString(CultureInfo.InvariantCulture),
                    Title = item.Title,
                    // A closed section holds nothing: a body can be a megabyte.
                    Children = index == open ? [item.Content()] : [],
                }),
            ],
        };
    }
}
