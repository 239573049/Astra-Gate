using Astra.Desktop.Core.I18n;
using Astra.Desktop.Core.Requests;
using Astra.Desktop.Core.Traces;

namespace Astra.Desktop.Components.Requests;

/// <summary>
/// The request table's columns and what each draws. Lines follow the web's body leading (1.4): 18.2 px at 13 px text and 15.4 px at 11 px, so the model
/// cell's three lines make the same 52–54 px rows.
/// </summary>
internal static class RequestCells
{
    private const string Line13 = "leading-[18.2px]";
    private const string Line11 = "leading-[15.4px]";

    private static TraceText T => TraceTexts.FromLoc;

    /// <summary>The columns, left to right. The time sorts as a number (web <c>Date.parse</c>), which makes it right-aligned.</summary>
    public static IReadOnlyList<RequestColumn> Columns { get; } =
    [
        new("time", "requests.col.time", 92, true, r => r.Time, (r, ctx) => Plain(RequestFormat.Time(r.Summary.StartedAtUtc, Loc.Language, ctx.Clock.Now, ctx.TimeZone), num: true)),
        new("model", "requests.col.model", 320, false, r => r.Model, (r, _) => Model(r)),
        new("client", "requests.col.client", 72, false, r => r.ClientName, (r, _) => Client(r)),
        new("token", "requests.col.token", 110, false, r => r.Token, (r, _) => Token(r)),
        new("provider", "requests.col.provider", 130, false, r => r.Provider, Provider),
        new("status", "requests.col.status", 104, false, r => r.Status, (r, _) => Status(r)),
        new("ttft", "requests.col.ttft", 88, true, r => r.Ttft, Ttft),
        new("tps", "requests.col.tps", 92, true, r => r.Tps, (r, _) => Plain(RequestFormat.Tps(r.Summary.OutputTps), true, Loc.T("requests.detail.tps"))),
        new("tokens", "requests.col.tokens", 116, true, r => r.Tokens, (r, _) => TwoLine(RequestPresentation.TokensCell(UsageSplit.Of(r.Summary), T), Ink.Foreground)),
        new("cache", "requests.col.cache", 136, true, r => r.Cache, (r, _) => TwoLine(RequestPresentation.CacheCell(UsageSplit.Of(r.Summary), T), Ink.Success, small: true)),
        new("context", "requests.col.context", 92, true, r => r.ContextFill, (r, _) => Context(r)),
        new("cost", "requests.col.cost", 92, true, r => r.Cost, (r, _) => Ui.Text(TraceFormat.Nanos(r.Summary.CostNanoUsd), 13, r.Summary.UsageSource == "missing" ? Ink.Warning : Ink.Foreground, cls: "tabular-nums")),
    ];

    /// <summary>The columns as a CSS grid: extra width is shared in proportion.</summary>
    public static string Grid { get; } = "grid-template-columns:" + string.Join(' ', Columns.Select(c => $"minmax(0,{c.Width}fr)"));

    private static Node Plain(string text, bool num = false, string? tip = null) => Ui.Tip(tip, Ui.Text(text, 13, cls: Ui.Join(Line13, num ? "tabular-nums" : null)));

    private static Node IconText(Node? icon, string text) => new Div
    {
        Class = "flex min-w-0 flex-row items-center gap-1.5",
        Children = [icon, Plain(text)],
    };

    // Web: the name group (mark, name, mapped model) keeps together and the reasoning / routing badges wrap below it.
    private static Node Model(RequestRowViewModel row)
    {
        var r = row.Summary;
        return new Div
        {
            Class = "flex min-w-0 flex-col",
            Children =
            [
                new Div
                {
                    Class = "flex min-w-0 flex-row flex-wrap items-center gap-x-1.5",
                    Children =
                    [
                        new Div
                        {
                            Class = "flex min-h-[18.2px] max-w-full min-w-0 flex-row items-center gap-1.5",
                            Children =
                            [
                                BrandIcon.Model(string.IsNullOrEmpty(r.UpstreamModel) ? r.RequestedModel : r.UpstreamModel, 15),
                                Ui.Tip(r.RequestedModel, new Div { Class = "max-w-[267px] min-w-0 truncate text-[13px] leading-[18.2px] font-medium text-foreground hover:text-accent", Children = [string.IsNullOrEmpty(r.RequestedModel) ? "—" : r.RequestedModel] }),
                                RequestBadges.MappedModel(r.RequestedModel, r.UpstreamModel),
                            ],
                        },
                        RequestBadges.Reasoning(r.ReasoningEffort, r.ReasoningMode, r.ReasoningBudgetTokens),
                        RequestBadges.Routing(r.Routing),
                    ],
                },
                RequestBadges.ResponseModel(r.RequestedModel, r.UpstreamModel, r.ResponseModel, r.Status, labeled: true),
                RequestBadges.Protocol(r.InboundProtocol, r.UpstreamProtocol, r.Passthrough),
            ],
        };
    }

    private static Node Client(RequestRowViewModel row)
    {
        var r = row.Summary;
        var name = row.ClientName;
        return new Div
        {
            Class = "flex min-w-0 flex-row items-center gap-1",
            Children =
            [
                string.IsNullOrEmpty(r.ClientKind) ? Plain(name) : Ui.Tip(name, new Div { Class = "flex shrink-0", Children = [BrandIcon.Client(r.ClientKind, 20, glyph: true, fallbackName: name)] }),
                r.Remote
                    ? Ui.Tip(string.IsNullOrEmpty(r.ClientIp) ? Loc.T("requests.origin.remote") : Loc.T("requests.origin.remoteFrom", ("ip", r.ClientIp)), new Div { Class = "flex shrink-0", Children = [Ui.Icon(LucideIconKind.Globe, 14, Ink.Accent)] })
                    : null,
            ],
        };
    }

    private static Node Token(RequestRowViewModel row)
        => string.IsNullOrEmpty(row.Summary.TokenName) ? Plain("—") : IconText(Ui.Icon(LucideIconKind.KeyRound, 14, Ink.Muted), row.Summary.TokenName);

    private static Node Provider(RequestRowViewModel row, RequestTableContext ctx)
        => row.Summary.ProviderName is { Length: > 0 } name ? IconText(BrandIcon.Provider(name, ctx.Provider(row.Summary.ProviderId)?.Icon, 18), name) : Plain("—");

    private static Node Status(RequestRowViewModel row)
        => new Div { Class = "flex min-w-0", Children = [RequestBadges.Status(row.Summary.Status, row.Summary.HttpStatus, RequestPresentation.IsFailed(row.Summary.Status) ? Loc.T("requests.viewError") : null)] };

    private static Node Ttft(RequestRowViewModel row, RequestTableContext ctx)
        => row.Summary is { Status: "pending", TtftMs: null }
            ? new ElapsedText { Since = row.Summary.StartedAtUtc, Clock = ctx.Clock }
            : Plain(TraceFormat.Ms(row.Summary.TtftMs), true, "TTFT");

    private static Node Context(RequestRowViewModel row)
        => TwoLine(ContextPresentation.Cell(row.Summary.Context, T), row.Summary.Context?.Fill is { } fill ? InkOf(fill) : Ink.Foreground);

    /// <summary>The color of a context fill: danger from 90%, warning from 70%.</summary>
    public static Ink InkOf(double fill) => ContextPresentation.ToneOf(fill) switch
    {
        ContextPresentation.Tone.Danger => Ink.Danger,
        ContextPresentation.Tone.Warn => Ink.Warning,
        _ => Ink.Foreground,
    };

    private static Node TwoLine(TwoLineCell cell, Ink ink, bool small = false)
    {
        if (cell.Empty) return Ui.Tip(cell.EmptyTitle, Ui.Text(TraceFormat.Dash, 13, cls: "leading-[18.2px] opacity-50"));
        return new Div
        {
            Class = "flex flex-col gap-px",
            Children =
            [
                Ui.Tip(cell.FirstTitle, new Div { Class = Ui.Join("tabular-nums", small ? "text-[11px]" : "text-[13px]", small ? Line11 : Line13, ink.Class()), Children = [cell.First] }),
                cell.Second is null ? null : Ui.Tip(cell.SecondTitle, new Div { Class = "text-[11px] leading-[15.4px] text-secondary tabular-nums", Children = [cell.Second] }),
            ],
        };
    }
}
